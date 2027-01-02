using System.Security.Cryptography;
using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Time;

namespace Api.Auth;

/// <summary>
/// Log in with Google, creating the account the first time — specification
/// §7.1.8.
///
/// <para><b>A password account is never joined on the address alone.</b>
/// Registering with a password does not prove the address is yours, so
/// attaching a Google sign-in to whatever account already carries that
/// address would let somebody register a stranger's Gmail in advance and
/// share the account with them from then on. <see cref="LinkAsync"/> joins
/// the two once the caller has also proved they know the password.</para>
/// </summary>
public sealed class SignInWithGoogle(
    IGoogleIdentity google,
    IUserRepository users,
    IUnitOfWork uow,
    IPasswordHasher passwords,
    ITokenIssuer tokens)
{
    public async Task<UseCaseResult<AuthResponse>> HandleAsync(
        GoogleSignInRequest req, CancellationToken ct)
    {
        var (outcome, account) = await google.VerifyAsync(req.IdToken, ct);
        if (Unproven(outcome, account) is { } refused)
        {
            return refused;
        }
        var who = account!;

        // By `sub`, not by address: the address of a Google account can
        // change, its `sub` cannot.
        var known = await users.FindByGoogleAsync(who.Subject, ct);
        if (known is not null)
        {
            return await EnterAsync(known);
        }

        var email = who.Email.Trim().ToLowerInvariant();
        if (await users.EmailTakenAsync(email, ct))
        {
            return Taken();
        }

        var now = Clock.Now;
        var user = new Users
        {
            Id = Guid.NewGuid().ToString(),
            Email = email,
            Role = "user",
            IsActive = true,
            // A password nobody knows, so §7.1.2 keeps one path for every
            // account and simply never matches this one. "Forgot password"
            // is how its owner gets a real one.
            PasswordHash = passwords.Hash(
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
            GoogleSub = who.Subject,
            DisplayName = NameFor(who.Name, email),
            AvatarUrl = who.Picture is { Length: <= 500 } ? who.Picture : null,
            OnboardingCompletedAt = null,
            CreatedAt = now,
            UpdatedAt = now,
        };
        users.Add(user);

        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (WriteConflictException)
        {
            // Two first sign-ins at once, or a registration with the same
            // address in between. The unique keys let one through; this one
            // reads what won. See `RegisterAccount` for why the row has to be
            // forgotten first.
            uow.Forget(user);

            if (await users.FindByGoogleAsync(who.Subject, ct) is { } winner)
            {
                return await EnterAsync(winner);
            }
            if (await users.EmailTakenAsync(email, ct))
            {
                return Taken();
            }
            throw;
        }

        return await EnterAsync(user);
    }

    /// <summary>
    /// Attaches this Google account to the password account with the same
    /// address, then logs in — specification §7.1.9.
    ///
    /// <para>Both halves are needed. The token proves the address, the
    /// password proves the account: whoever registered a stranger's Gmail
    /// has only the second, and its real owner has only the first until
    /// "Forgot password" gives them a password of their own.</para>
    /// </summary>
    public async Task<UseCaseResult<AuthResponse>> LinkAsync(
        LinkGoogleRequest req, CancellationToken ct)
    {
        var (outcome, account) = await google.VerifyAsync(req.IdToken, ct);
        if (Unproven(outcome, account) is { } refused)
        {
            return refused;
        }
        var who = account!;

        // Already attached: a retry after a lost answer. The token alone
        // opens this account through `HandleAsync`, so nothing is given away.
        if (await users.FindByGoogleAsync(who.Subject, ct) is { } known)
        {
            return await EnterAsync(known);
        }

        // The address comes from the token, never from the request body.
        var user = await users.FindByEmailAsync(
            who.Email.Trim().ToLowerInvariant(), ct);
        if (user is null || !passwords.Verify(req.Password, user.PasswordHash))
        {
            return new UseCaseError(
                401, ErrorCode.InvalidCredentials, "Mật khẩu không đúng");
        }

        if (user.IsActive)
        {
            // A `sub` already there is another Google account that once had
            // this address. Replacing it would lock that one out.
            if (user.GoogleSub is not null)
            {
                return new UseCaseError(
                    409, ErrorCode.EmailAlreadyExists,
                    "Tài khoản này đã liên kết với một tài khoản Google "
                    + "khác. Hãy đăng nhập bằng mật khẩu.");
            }

            user.GoogleSub = who.Subject;
            user.UpdatedAt = Clock.Now;
            await uow.SaveChangesAsync(ct);
        }

        return await EnterAsync(user);
    }

    /// <summary>Why a token is not accepted, or <c>null</c> when it is.</summary>
    private static UseCaseError? Unproven(
        GoogleOutcome outcome, GoogleAccount? who)
        => outcome == GoogleOutcome.Unavailable
            ? new UseCaseError(
                503, ErrorCode.GoogleUnavailable,
                "Chưa đăng nhập được bằng Google, vui lòng thử lại sau")
            // An unverified address is one Google itself does not vouch for.
            : outcome != GoogleOutcome.Valid || who is not { EmailVerified: true }
                ? new UseCaseError(
                    401, ErrorCode.TokenInvalid,
                    "Không xác minh được tài khoản Google, vui lòng thử lại")
                : null;

    /// <summary>
    /// The Google name, held to the bounds registration sets, or the part of
    /// the address before the <c>@</c> when Google sent none that fits.
    /// </summary>
    public static string NameFor(string? name, string email)
    {
        foreach (var candidate in new[] { name, email.Split('@')[0] })
        {
            var trimmed = candidate?.Trim() ?? string.Empty;
            if (trimmed.Length > 100)
            {
                trimmed = trimmed[..100].Trim();
            }
            if (trimmed.Length >= 2)
            {
                return trimmed;
            }
        }
        return "Người dùng";
    }

    private async Task<UseCaseResult<AuthResponse>> EnterAsync(Users user)
        => user.IsActive
            ? AuthResponseBuilder.Build(
                await tokens.IssueAsync(
                    user, onboarded: user.OnboardingCompletedAt is not null),
                user)
            : new UseCaseError(
                403, ErrorCode.AccountDisabled,
                "Tài khoản đã bị khóa, vui lòng liên hệ quản trị");

    private static UseCaseError Taken()
        => new(409, ErrorCode.EmailAlreadyExists,
               "Email này đã đăng ký bằng mật khẩu. Hãy đăng nhập bằng mật "
               + "khẩu.");
}

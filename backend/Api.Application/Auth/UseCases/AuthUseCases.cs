using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Time;

namespace Api.Auth;

/// <summary>The §7.1.1 and §7.1.2 body, built from a fresh token pair.</summary>
public static class AuthResponseBuilder
{
    public static AuthResponse Build(TokenPair pair, Users user)
        => new()
        {
            AccessToken = pair.AccessToken,
            RefreshToken = pair.RefreshToken,
            ExpiresIn = pair.ExpiresInSeconds,
            User = new UserSummary
            {
                Id = user.Id,
                Email = user.Email,
                DisplayName = user.DisplayName,
                AvatarUrl = user.AvatarUrl,
                OnboardingCompletedAt = user.OnboardingCompletedAt,
                CreatedAt = user.CreatedAt,
            },
        };
}

/// <summary>Register — specification §7.1.1.</summary>
public sealed class RegisterAccount(
    IUserRepository users,
    IUnitOfWork uow,
    IPasswordHasher passwords,
    ITokenIssuer tokens)
{
    public async Task<UseCaseResult<AuthResponse>> HandleAsync(
        RegisterRequest req, CancellationToken ct)
    {
        // Emails are matched case-INSENSITIVELY. `users.email` is UNIQUE with
        // the `utf8mb4_unicode_ci` collation, so the database already treats
        // `A@x.com` and `a@x.com` as one — but storing whatever form the user
        // typed would make logging in with a different form depend on the
        // collation rather than on the code, and that changes with the server
        // configuration. Normalise to lower case right here.
        var email = req.Email.Trim().ToLowerInvariant();
        if (await users.EmailTakenAsync(email, ct))
        {
            return Taken();
        }

        var now = Clock.Now;
        var user = new Users
        {
            Id = Guid.NewGuid().ToString(),
            Email = email,
            // `role` defaults to `user`. `role` is NEVER taken from the
            // request body — that is how someone grants themselves admin
            // rights with one line of JSON.
            Role = "user",
            IsActive = true,
            PasswordHash = passwords.Hash(req.Password),
            DisplayName = req.DisplayName.Trim(),
            AvatarUrl = null,
            // `null` = the exploratory swipe session is not finished, so they
            // are still in Stage 0.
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
            // Two registrations for the same email at the same time: the
            // check above lets both through, and then `UNIQUE (email)` stops
            // the second one. This is why that UNIQUE constraint has to
            // exist — a check at the application layer is never atomic.
            //
            // AND THE ROW JUST ADDED HAS TO BE FORGOTTEN before querying:
            // otherwise it would be written again on the next save in the
            // same request scope.
            uow.Forget(user);

            if (await users.EmailTakenAsync(email, ct))
            {
                return Taken();
            }
            throw;
        }

        return AuthResponseBuilder.Build(
            await tokens.IssueAsync(user, onboarded: false), user);
    }

    private static UseCaseError Taken()
        => new(409, ErrorCode.EmailAlreadyExists, "Email này đã được đăng ký");
}

/// <summary>Log in — specification §7.1.2.</summary>
public sealed class SignIn(
    IUserRepository users,
    IPasswordHasher passwords,
    ITokenIssuer tokens)
{
    public async Task<UseCaseResult<AuthResponse>> HandleAsync(
        LoginRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await users.FindByEmailAsync(email, ct);

        // THE PASSWORD IS VERIFIED EVEN WHEN THERE IS NO SUCH USER, against a
        // dummy hash.
        //
        // Returning early when the email does not exist leaks information
        // through the response time: BCrypt takes around 100 ms, so "no such
        // email" would answer instantly while "wrong password" took 100 ms.
        // Timing the responses then reads out which emails are registered —
        // exactly what §7.1.2 tries to hide by returning one single error
        // code.
        var hash = user?.PasswordHash ?? passwords.DummyHash;
        var matches = passwords.Verify(req.Password, hash);

        if (user is null || !matches)
        {
            return new UseCaseError(
                401, ErrorCode.InvalidCredentials,
                "Email hoặc mật khẩu không đúng");
        }

        // A disabled account is told so plainly rather than given
        // INVALID_CREDENTIALS: a genuine user needs to know to contact an
        // administrator instead of sitting there retrying their password. The
        // check comes AFTER the password has been verified — otherwise anyone
        // could probe which accounts are disabled.
        if (!user.IsActive)
        {
            return new UseCaseError(
                403, ErrorCode.AccountDisabled,
                "Tài khoản đã bị khóa, vui lòng liên hệ quản trị");
        }

        return AuthResponseBuilder.Build(
            await tokens.IssueAsync(
                user, onboarded: user.OnboardingCompletedAt is not null),
            user);
    }
}

/// <summary>Refresh a token — specification §7.1.3.</summary>
public sealed class RefreshSession(
    IUserRepository users,
    ITokenIssuer tokens)
{
    public async Task<UseCaseResult<RefreshResponse>> HandleAsync(
        RefreshRequest req, CancellationToken ct)
    {
        var (outcome, row) = await tokens.InspectAsync(req.RefreshToken);

        if (outcome == RefreshOutcome.Reused && row is not null)
        {
            // An already-revoked token sent in again. Two possibilities, and
            // they cannot be told apart: a genuine user who lost their
            // connection mid-rotation, or a token that has leaked. Cut the
            // whole chain.
            await tokens.RevokeFamilyAsync(row.Id);
            return Invalid(
                "refreshToken đã bị thu hồi — vui lòng đăng nhập lại");
        }

        if (outcome != RefreshOutcome.Valid || row is null)
        {
            return Invalid("refreshToken không hợp lệ hoặc đã hết hạn");
        }

        var user = await users.FindAsync(row.UserId, ct);
        if (user is null || !user.IsActive)
        {
            // The account was disabled after the token was issued. Revoke
            // them all, otherwise that person could keep refreshing for 30
            // days.
            await tokens.RevokeAllAsync(row.UserId);
            return Invalid("Tài khoản không còn hoạt động");
        }

        var pair = await tokens.RotateAsync(
            user,
            onboarded: user.OnboardingCompletedAt is not null,
            oldId: row.Id);

        if (pair is null)
        {
            // LOST THE RACE: between the inspection above and the row claim
            // inside the rotation, another request revoked this exact token.
            // The same token was sent in twice — indistinguishable from a
            // leak, so it is handled exactly like a reuse.
            //
            // Which means a duplicate submission (the user tapping twice, or
            // the app retrying after a dropped packet) will LOG THE USER OUT.
            // That is the price of reuse detection, and it was already
            // accepted in the `Reused` branch above; this only makes it hold
            // under concurrency too.
            await tokens.RevokeFamilyAsync(row.Id);
            return Invalid(
                "refreshToken đã được dùng ở một yêu cầu khác — vui lòng "
                + "đăng nhập lại");
        }

        return new RefreshResponse
        {
            AccessToken = pair.AccessToken,
            RefreshToken = pair.RefreshToken,
            ExpiresIn = pair.ExpiresInSeconds,
        };
    }

    private static UseCaseError Invalid(string message)
        => new(401, ErrorCode.TokenInvalid, message);
}

/// <summary>Account information — specification §7.1.4.</summary>
public sealed class GetMyAccount(IUserRepository users)
{
    public async Task<UseCaseResult<MeResponse>> HandleAsync(
        string userId, CancellationToken ct)
    {
        var me = await users.MeAsync(userId, ct);
        // The active-account filter already looked up `is_active` before
        // reaching here, so this branch only runs when the user was deleted
        // BETWEEN the two queries.
        //
        // `IsActive` is NOT checked again. That filter does it for EVERY
        // authenticated endpoint; a second check here would be dead code
        // that looks like a safety net.
        return me is null
            ? new UseCaseError(
                401, ErrorCode.TokenInvalid, "Tài khoản không còn tồn tại")
            : me;
    }
}

/// <summary>
/// Rename the account — <b>not in the specification</b>.
///
/// <para>§6 lists seven authentication endpoints and not one of them edits
/// the account itself, while the app has a settings screen for the display
/// name. The name was typed, shown, and lost on the next launch.</para>
/// </summary>
public sealed class RenameAccount(
    IUserRepository users,
    IUnitOfWork uow,
    GetMyAccount me)
{
    public async Task<UseCaseResult<MeResponse>> HandleAsync(
        string userId, UpdateAccountRequest req, CancellationToken ct)
    {
        var user = await users.FindAsync(userId, ct);
        if (user is null)
        {
            return new UseCaseError(
                401, ErrorCode.TokenInvalid, "Tài khoản không còn tồn tại");
        }

        // Trimming happens after `MinLength(2)` has already passed, so a name
        // of two spaces would be stored as empty. The check is repeated here
        // on the trimmed value.
        var name = req.DisplayName.Trim();
        if (name.Length < 2)
        {
            return UseCaseError.Invalid(
                "displayName", "Tên hiển thị tối thiểu 2 ký tự");
        }

        user.DisplayName = name;
        user.UpdatedAt = Clock.Now;
        await uow.SaveChangesAsync(ct);

        // Answers with the same body as §7.1.4, so the client has one shape
        // to parse and does not need a second call to see the result.
        return await me.HandleAsync(userId, ct);
    }
}

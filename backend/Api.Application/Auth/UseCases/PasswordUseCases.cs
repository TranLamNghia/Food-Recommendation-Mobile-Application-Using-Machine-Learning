using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Auth;

/// <summary>Shared by §7.1.6 and §7.1.7.</summary>
public static class ResetFlow
{
    public const string Done = "Đã đổi mật khẩu. Hãy đăng nhập lại.";

    /// <summary>How long a reset code lives.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>How many codes one account may be issued per window.</summary>
    public const int CodesPerWindow = 3;

    /// <summary>
    /// The reset link is no good — wrong, expired, or already spent.
    ///
    /// <para>It deliberately will not say which of the three, because
    /// telling an unauthenticated caller whether a token merely expired is
    /// telling them the token existed.</para>
    /// </summary>
    public static UseCaseError CodeInvalid()
        => new(400, ErrorCode.ResetTokenInvalid,
               "Mã đặt lại không đúng, đã hết hạn hoặc đã được dùng. Hãy "
               + "gửi lại yêu cầu quên mật khẩu.");

    /// <summary>
    /// After the password changes, every other way into the account goes:
    /// all refresh tokens (§7.1.7), and every reset code still alive.
    /// </summary>
    public static async Task CloseOtherWaysInAsync(
        IPasswordResetRepository resets, ITokenIssuer tokens,
        string userId, DateTime now, CancellationToken ct)
    {
        await resets.CloseAllAsync(userId, now, ct);
        await tokens.RevokeAllAsync(userId);
    }
}

/// <summary>Forgot password — specification §7.1.5.</summary>
public sealed class RequestResetCode(
    IUserRepository users,
    IPasswordResetRepository resets,
    IResetCodeChannel channel,
    IUnitOfWork uow,
    ILogger<RequestResetCode> log)
{
    public async Task<UseCaseResult<MessageResponse>> HandleAsync(
        ForgotPasswordRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim().ToLowerInvariant();
        var user = await users.FindByEmailAsync(email, ct);

        // A disabled account gets no code: resetting the password would not
        // let it log in, and a mail saying otherwise would be a lie.
        if (user is { IsActive: true })
        {
            var now = Clock.Now;
            var recent = await resets.CodesSinceAsync(
                user.Id, now - ResetFlow.CodeLifetime, ct);

            // **OVER THE LIMIT STILL ANSWERS 202**, unlike the 429 §7.1.5
            // lists. A 429 here only ever happens to a REGISTERED address —
            // a stranger's creates no row to count — so four requests would
            // read out whether an address has an account, exactly what the
            // 202 exists to hide. The per-IP limiter is where 429 comes
            // from, and it answers the same for every address.
            if (recent < ResetFlow.CodesPerWindow)
            {
                var (token, hash) = channel.NewCode();
                var expires = now + ResetFlow.CodeLifetime;
                resets.Add(new PasswordResets
                {
                    Id = Guid.NewGuid().ToString(),
                    UserId = user.Id,
                    TokenHash = hash,
                    // One instant for both, so `chk_reset_window` holds.
                    CreatedAt = now,
                    ExpiresAt = expires,
                });
                await uow.SaveChangesAsync(ct);

                if (!channel.TryEnqueue(
                        user.Email, user.DisplayName, token, expires))
                {
                    log.LogError(
                        "The reset mail queue is full; a code was stored "
                        + "but its mail was dropped.");
                }
            }
            else
            {
                log.LogInformation(
                    "Reset code not issued: {Limit} already in the last "
                    + "{Minutes} minutes for one account.",
                    ResetFlow.CodesPerWindow,
                    ResetFlow.CodeLifetime.TotalMinutes);
            }
        }

        return new MessageResponse
        {
            Message = "Nếu email này đã đăng ký, hướng dẫn đặt lại đã được gửi.",
        };
    }
}

/// <summary>Reset password — specification §7.1.6.</summary>
public sealed class ResetPassword(
    IUserRepository users,
    IPasswordResetRepository resets,
    IResetCodeChannel channel,
    IPasswordHasher passwords,
    ITokenIssuer tokens,
    IUnitOfWork uow)
{
    public async Task<UseCaseResult<MessageResponse>> HandleAsync(
        ResetPasswordRequest req, CancellationToken ct)
    {
        var hash = channel.HashOf(req.Token);
        var now = Clock.Now;

        var row = await resets.FindByHashAsync(hash, ct);
        var user = row is null ? null : await users.FindAsync(row.UserId, ct);

        // Unknown, used, expired and disabled all get the same answer: the
        // code is no good, ask for another. Which of them it was is nothing
        // the holder of a bad code needs to know.
        if (row is null || row.UsedAt is not null || row.ExpiresAt <= now
            || user is null || !user.IsActive)
        {
            return ResetFlow.CodeInvalid();
        }

        await using var tx = await uow.BeginTransactionAsync(ct);

        var claimed = await resets.ClaimAsync(row.Id, now, ct);
        if (claimed == 0)
        {
            await tx.RollbackAsync(ct);
            return ResetFlow.CodeInvalid();
        }

        user.PasswordHash = passwords.Hash(req.NewPassword);
        user.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);

        await ResetFlow.CloseOtherWaysInAsync(
            resets, tokens, user.Id, now, ct);
        await tx.CommitAsync(ct);

        return new MessageResponse { Message = ResetFlow.Done };
    }
}

/// <summary>Change password — specification §7.1.7.</summary>
public sealed class ChangePassword(
    IUserRepository users,
    IPasswordResetRepository resets,
    IPasswordHasher passwords,
    ITokenIssuer tokens,
    IUnitOfWork uow)
{
    public async Task<UseCaseResult<MessageResponse>> HandleAsync(
        string userId, ChangePasswordRequest req, CancellationToken ct)
    {
        var user = await users.FindAsync(userId, ct);
        if (user is null)
        {
            return new UseCaseError(
                401, ErrorCode.TokenInvalid, "Tài khoản không còn tồn tại");
        }

        // Asked again although the token is valid — §7.1.7: the token sits
        // on a phone, and a phone can be in somebody else's hand.
        if (!passwords.Verify(req.CurrentPassword, user.PasswordHash))
        {
            return new UseCaseError(
                401, ErrorCode.InvalidCredentials,
                "Mật khẩu hiện tại không đúng");
        }

        if (passwords.Verify(req.NewPassword, user.PasswordHash))
        {
            return UseCaseError.Invalid(
                "newPassword", "Mật khẩu mới phải khác mật khẩu hiện tại");
        }

        var now = Clock.Now;
        await using var tx = await uow.BeginTransactionAsync(ct);
        user.PasswordHash = passwords.Hash(req.NewPassword);
        user.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);
        await ResetFlow.CloseOtherWaysInAsync(
            resets, tokens, user.Id, now, ct);
        await tx.CommitAsync(ct);

        return new MessageResponse { Message = ResetFlow.Done };
    }
}

using Api.Abstractions;
using Api.Http;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Admin;

/// <summary>The account list — specification §7.11.3.</summary>
public sealed class ListAccounts(IAdminUserRepository users)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    private static readonly string[] Roles = ["user", "admin"];
    private static readonly string[] Stages =
        ["cold", "content", "hybrid", "ml"];

    public async Task<UseCaseResult<AdminUserPageResponse>> HandleAsync(
        string? role, bool? isActive, string? stage, string? q,
        int page, int pageSize, CancellationToken ct)
    {
        if (page < 1)
        {
            return UseCaseError.Invalid("page", "Trang phải từ 1 trở lên");
        }
        if (pageSize is < 1 or > MaxPageSize)
        {
            return UseCaseError.Invalid(
                "pageSize",
                $"Số tài khoản mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        if (role is not null && !Roles.Contains(role))
        {
            return UseCaseError.Invalid("role", "Vai trò không hợp lệ");
        }
        if (stage is not null && !Stages.Contains(stage))
        {
            return UseCaseError.Invalid("stage", "Giai đoạn không hợp lệ");
        }
        return await users.PageAsync(
            role, isActive, stage, q, page, pageSize, ct);
    }
}

/// <summary>
/// Lock or unlock one account — specification §7.11.4.
/// </summary>
public sealed class SetAccountActive(
    IAdminUserRepository users,
    ISessionRevoker sessions,
    IUnitOfWork uow,
    ILogger<SetAccountActive> log)
{
    public async Task<UseCaseResult<AdminUserPatchResponse>> HandleAsync(
        string callerId, string id, AdminUserPatchRequest req,
        CancellationToken ct)
    {
        var target = await users.FindAsync(id, ct);
        if (target is null)
        {
            return UseCaseError.NotFound("Không tìm thấy tài khoản này");
        }

        var locking = req.IsActive is false;

        // 409, not 403: the caller has every right to lock accounts, this
        // one just cannot be theirs. Locking yourself revokes your own
        // sessions in the same request, so the next call fails and there may
        // be no other administrator left to undo it.
        if (locking && string.Equals(id, callerId, StringComparison.Ordinal))
        {
            return new UseCaseError(
                409, ErrorCode.SelfLockForbidden,
                "Không thể tự khóa tài khoản đang dùng");
        }

        if (locking && string.IsNullOrWhiteSpace(req.Reason))
        {
            // Required when locking only. "Why is this account locked" has
            // to be answerable later, and the log is the only place that
            // answer can live — there is no column for it.
            return UseCaseError.Invalid(
                "reason", "Phải ghi lý do khi khóa tài khoản");
        }

        // Already in the requested state: answer 200 with what is true
        // rather than an error. Two administrators clicking the same button
        // is not a conflict, and the second one still wants the sessions
        // gone.
        var changed = target.IsActive != req.IsActive!.Value;
        target.IsActive = req.IsActive!.Value;
        target.UpdatedAt = Clock.Now;

        var revoked = 0;
        if (locking)
        {
            // Count before revoking: revoking reports nothing, and after it
            // runs there is nothing left to count.
            revoked = await users.LiveSessionCountAsync(id, ct);
        }

        await uow.SaveChangesAsync(ct);

        if (locking)
        {
            // AFTER THE SAVE, so a failed write cannot leave the sessions
            // revoked on an account that is still active.
            //
            // The access token is already dead without this: the active-
            // account filter refuses every request from an inactive account
            // on the next call. This is for the refresh token, which would
            // otherwise mint a fresh access token for another 30 days.
            await sessions.RevokeAllAsync(id);
        }

        log.LogInformation(
            "Admin {Admin} set user {User} isActive={State} "
            + "(changed={Changed}, sessionsRevoked={Revoked}): {Reason}",
            callerId, id, req.IsActive, changed, revoked,
            string.IsNullOrWhiteSpace(req.Reason)
                ? "(no reason given)"
                : req.Reason);

        return new AdminUserPatchResponse
        {
            User = AdminUserRow.Row(
                target, await users.PreferenceProfileAsync(id, ct)),
            SessionsRevoked = revoked,
        };
    }
}

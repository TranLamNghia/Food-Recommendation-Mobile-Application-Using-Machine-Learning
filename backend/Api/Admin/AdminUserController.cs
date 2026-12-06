using Api.Auth;
using Api.Data;
using Api.Http;
using Api.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <summary>
/// Listing accounts and locking them — specification §7.11.3 and §7.11.4.
///
/// <para><b>There is no delete endpoint, and that is a decision rather than
/// an omission.</b> Eleven tables reference <c>users</c> with
/// <c>ON DELETE CASCADE</c>, and one of them is
/// <c>ml_training_samples</c>. Deleting a person therefore removes rows from
/// a <c>dataset_version</c> that has already been frozen and trained on:
/// <c>ml_models.n_train</c> stops matching the data behind it, and every
/// figure in <c>ml_evaluations</c> — the numbers Chapter 3 reports — stops
/// reproducing. Nothing would raise an error. The report would simply cite
/// results nobody can obtain again.</para>
///
/// <para>So locking is a soft delete: <c>is_active = 0</c>, live sessions
/// revoked, sign-in refused with <c>403 ACCOUNT_DISABLED</c>. A genuine
/// erasure request is handled outside the API, and it has to be followed by
/// building a <b>new</b> <c>dataset_version</c> rather than editing the old
/// one.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/users")]
[Authorize]
[AdminOnly]
public sealed class AdminUserController(
    AppDbContext db,
    TokenService tokens,
    ILogger<AdminUserController> log) : ControllerBase
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    /// <summary><c>user_preference_profiles.stage</c>'s ENUM.</summary>
    private static readonly string[] Stages = ["cold", "content", "hybrid", "ml"];

    /// <summary><c>users.role</c>'s ENUM.</summary>
    private static readonly string[] Roles = ["user", "admin"];

    private ObjectResult Fail(int status, string code, string message)
        => ApiProblem.Make(status, code, message, HttpContext.TraceIdentifier);

    private ObjectResult Invalid(string field, string message)
        => ApiProblem.Make(
            400, ErrorCode.ValidationFailed, "Dữ liệu gửi lên không hợp lệ",
            HttpContext.TraceIdentifier,
            [new ApiError.FieldError { Field = field, Message = message }]);

    private string? CallerId => User.FindFirst("sub")?.Value;

    // ── §7.11.3 — the list ────────────────────────────────────────────

    /// <summary><c>GET /admin/users</c> — accounts, filtered.</summary>
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? role = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? q = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        if (page < 1)
        {
            return Invalid("page", "Trang phải từ 1 trở lên");
        }
        if (pageSize is < 1 or > MaxPageSize)
        {
            return Invalid(
                "pageSize", $"Số tài khoản mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        if (role is not null && !Roles.Contains(role))
        {
            return Invalid("role", "Vai trò không hợp lệ");
        }
        if (stage is not null && !Stages.Contains(stage))
        {
            return Invalid("stage", "Giai đoạn không hợp lệ");
        }

        // A LEFT join, because a user with no preference profile row is a
        // normal state — everybody is in it until their first swipe — and an
        // inner join would hide exactly the newest accounts.
        var rows =
            from u in db.Users.AsNoTracking()
            join p in db.UserPreferenceProfiles.AsNoTracking()
                on u.Id equals p.UserId into pp
            from p in pp.DefaultIfEmpty()
            select new { User = u, Profile = p };

        if (role is not null)
        {
            rows = rows.Where(x => x.User.Role == role);
        }
        if (isActive is not null)
        {
            rows = rows.Where(x => x.User.IsActive == isActive);
        }
        if (stage is not null)
        {
            rows = rows.Where(x => x.Profile != null && x.Profile.Stage == stage);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            // Email only, per §7.11.3. Not display name: two people may
            // share one, and the field an administrator is given to find an
            // account by is the one that is unique.
            var needle = q.Trim();
            rows = rows.Where(x => x.User.Email.Contains(needle));
        }

        var total = await rows.CountAsync(ct);

        var slice = await rows
            // Newest first: the reason to open this screen is almost always
            // something that just happened. Id breaks the tie, so a page
            // boundary cannot drop an account created in the same second.
            .OrderByDescending(x => x.User.CreatedAt)
            .ThenBy(x => x.User.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new AdminUserPageResponse
        {
            Items = [.. slice.Select(x => Row(x.User, x.Profile))],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        });
    }

    // ── §7.11.4 — lock or unlock ──────────────────────────────────────

    /// <summary>
    /// <c>PATCH /admin/users/{id}</c> — lock or unlock one account.
    /// </summary>
    [HttpPatch("{id}")]
    public async Task<IActionResult> Patch(
        string id,
        AdminUserPatchRequest req,
        CancellationToken ct = default)
    {
        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (target is null)
        {
            return Fail(404, ErrorCode.NotFound, "Không tìm thấy tài khoản này");
        }

        var locking = req.IsActive is false;

        // 409, not 403: the caller has every right to lock accounts, this
        // one just cannot be theirs. Locking yourself revokes your own
        // sessions in the same request, so the next call fails and there may
        // be no other administrator left to undo it.
        if (locking && string.Equals(id, CallerId, StringComparison.Ordinal))
        {
            return Fail(409, ErrorCode.SelfLockForbidden,
                        "Không thể tự khóa tài khoản đang dùng");
        }

        if (locking && string.IsNullOrWhiteSpace(req.Reason))
        {
            // Required when locking only. "Why is this account locked" has
            // to be answerable later, and the log is the only place that
            // answer can live — there is no column for it.
            return Invalid("reason", "Phải ghi lý do khi khóa tài khoản");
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
            // Count before revoking: `RevokeAllAsync` reports nothing, and
            // after it runs there is nothing left to count.
            revoked = await db.RefreshTokens
                .CountAsync(t => t.UserId == id && t.RevokedAt == null, ct);
        }

        await db.SaveChangesAsync(ct);

        if (locking)
        {
            // After the save, so a failed write cannot leave the sessions
            // revoked on an account that is still active.
            //
            // The access token is already dead without this:
            // `ActiveAccountFilter` refuses every request from an inactive
            // account on the next call. This is for the refresh token,
            // which would otherwise mint a fresh access token for another
            // 30 days.
            await tokens.RevokeAllAsync(id);
        }

        log.LogInformation(
            "Admin {Admin} set user {User} isActive={State} "
            + "(changed={Changed}, sessionsRevoked={Revoked}): {Reason}",
            CallerId, id, req.IsActive, changed, revoked,
            string.IsNullOrWhiteSpace(req.Reason) ? "(no reason given)"
                                                  : req.Reason);

        var profile = await db.UserPreferenceProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == id, ct);

        return Ok(new AdminUserPatchResponse
        {
            User = Row(target, profile),
            SessionsRevoked = revoked,
        });
    }

    // ── Shared ────────────────────────────────────────────────────────

    private static AdminUserListItemDto Row(
        Entities.Users user, Entities.UserPreferenceProfiles? profile)
        => new()
        {
            Id = user.Id,
            Email = user.Email,
            DisplayName = user.DisplayName,
            Role = user.Role,
            IsActive = user.IsActive,
            OnboardingCompletedAt = user.OnboardingCompletedAt,
            // Null rather than "cold" when there is no row: nothing has been
            // computed for this person yet, which is not the same as having
            // been computed and come out empty.
            Stage = profile?.Stage,
            NSignals = profile is null ? null : (int)profile.NSignals,
            CreatedAt = user.CreatedAt,
        };
}

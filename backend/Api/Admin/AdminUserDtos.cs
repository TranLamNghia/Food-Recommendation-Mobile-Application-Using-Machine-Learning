using System.ComponentModel.DataAnnotations;

namespace Api.Admin;

/// <summary>One page of accounts — specification §7.11.3.</summary>
public sealed class AdminUserPageResponse
{
    public List<AdminUserListItemDto> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalItems { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>
/// One account as the admin list shows it.
///
/// <para><b>What this type leaves out is the point of it.</b> No height, no
/// weight, no BMI, no declared conditions, no diary. §7.11.3 says so in one
/// line — "the account screen needs to know who is active, not who weighs
/// what" — and the way to honour that is a DTO that has nowhere to put the
/// body measurements, rather than a query that remembers not to select
/// them. A field that does not exist cannot be added by accident to make a
/// screen slightly more useful.</para>
///
/// <para><c>stage</c> and <c>nSignals</c> are the exception, and they are
/// not medical: they say how much the recommender knows about a person, so
/// an administrator looking at "why are this user's suggestions poor" has
/// the answer without opening their profile.</para>
/// </summary>
public sealed class AdminUserListItemDto
{
    public string Id { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public DateTime? OnboardingCompletedAt { get; init; }

    /// <summary>
    /// <c>cold</c> / <c>content</c> / <c>hybrid</c> / <c>ml</c>, or
    /// <c>null</c> when the person has no preference profile row yet.
    ///
    /// <para><c>null</c> and <c>"cold"</c> are different states and are
    /// kept apart: no row means nothing has ever been computed for them,
    /// while <c>cold</c> means it was computed and came out empty.</para>
    /// </summary>
    public string? Stage { get; init; }

    public int? NSignals { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>
/// The body of <c>PATCH /admin/users/{id}</c> — specification §7.11.4.
/// </summary>
public sealed class AdminUserPatchRequest
{
    [Required(ErrorMessage = "Thiếu trạng thái tài khoản")]
    public bool? IsActive { get; init; }

    /// <summary>
    /// Why the account was locked or unlocked.
    ///
    /// <para>Required when locking and ignored when unlocking. It is not
    /// stored — there is no column for it — it goes to the log, which is
    /// the only place an answer to "why is this account locked" can be
    /// found later. Making it required is what stops the log line being
    /// <c>reason=null</c> for every lock ever made.</para>
    /// </summary>
    [StringLength(500, ErrorMessage = "Lý do tối đa 500 ký tự")]
    public string? Reason { get; init; }
}

/// <summary>What <c>PATCH /admin/users/{id}</c> answers.</summary>
public sealed class AdminUserPatchResponse
{
    public AdminUserListItemDto User { get; init; } = new();

    /// <summary>
    /// How many refresh tokens were revoked by this call.
    ///
    /// <para>Returned because §7.11.4 promises live sessions die
    /// immediately, and a promise with no observable result is one nobody
    /// notices breaking. 0 is a normal answer: the person may have had no
    /// live session.</para>
    /// </summary>
    public int SessionsRevoked { get; init; }
}

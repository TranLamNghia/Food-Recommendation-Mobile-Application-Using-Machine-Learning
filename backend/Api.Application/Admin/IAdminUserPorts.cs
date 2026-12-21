using Api.Entities;

namespace Api.Admin;

/// <summary>Accounts, for an administrator — §7.11.3 and §7.11.4.</summary>
public interface IAdminUserRepository
{
    /// <summary>One page of accounts, filtered.</summary>
    Task<AdminUserPageResponse> PageAsync(
        string? role, bool? isActive, string? stage, string? q,
        int page, int pageSize, CancellationToken ct);

    /// <summary>One account, tracked, or <c>null</c>.</summary>
    Task<Users?> FindAsync(string id, CancellationToken ct);

    /// <summary>
    /// How many sessions this account still has. Counted BEFORE revoking:
    /// revoking reports nothing, and afterwards there is nothing to count.
    /// </summary>
    Task<int> LiveSessionCountAsync(string id, CancellationToken ct);

    /// <summary>The preference profile, read-only, or <c>null</c>.</summary>
    Task<UserPreferenceProfiles?> PreferenceProfileAsync(
        string id, CancellationToken ct);
}

/// <summary>
/// Ending every session of one account.
/// </summary>
///
/// <remarks>
/// <para>A port of its own because locking an account is the only thing in
/// the application layer that needs it, and the implementation is
/// <c>TokenService</c> — which signs JWTs and therefore belongs on the
/// infrastructure side.</para>
/// </remarks>
public interface ISessionRevoker
{
    Task RevokeAllAsync(string userId);
}

namespace Api.Admin;

/// <summary>
/// The two administration dashboards — specification §7.11.5 and §7.11.6.
/// </summary>
///
/// <remarks>
/// <para>Read-only and entirely aggregate: every figure is a count, a share
/// or a histogram over the whole table. There is no write side to pair with,
/// and nothing here is about one user.</para>
///
/// <para>One method per screen rather than one per figure. The numbers on a
/// screen are computed from the same filtered set and compared against each
/// other, so splitting them would mean re-deriving that set per call — and
/// two figures on one screen could then disagree.</para>
/// </remarks>
public interface IAdminStatsReader
{
    /// <summary>People: sign-ups, onboarding stages, declared conditions.</summary>
    Task<AdminUserStatsResponse> UsersAsync(
        DateOnly? from, DateOnly? to, CancellationToken ct);

    /// <summary>The shared catalogue: coverage, roles, missing nutrients.</summary>
    Task<AdminFoodStatsResponse> FoodsAsync(CancellationToken ct);
}

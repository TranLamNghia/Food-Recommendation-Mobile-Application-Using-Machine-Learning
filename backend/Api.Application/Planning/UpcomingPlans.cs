namespace Api.Planning;

/// <summary>
/// Dropping the plans a changed profile has made wrong.
/// </summary>
///
/// <remarks>
/// <para>The app builds a week at a time, so when somebody declares an
/// allergy there are already seven stored days chosen without it, and
/// §7.6.1 would go on answering with them. Deleting the rows is enough:
/// the next read of each day finds nothing and builds it from the profile
/// as it is now.</para>
///
/// <para><b>A day with something eaten in it is kept.</b> It has started,
/// and its plan is what the diary is measured against.</para>
/// </remarks>
public static class UpcomingPlans
{
    /// <summary>
    /// Queues the removal of every plan from <paramref name="from"/> on that
    /// has nothing eaten in it. The caller saves.
    /// </summary>
    public static async Task DiscardAsync(
        IMealPlanRepository plans, string uid, DateOnly from,
        CancellationToken ct)
    {
        foreach (var plan in await plans.NotStartedFromAsync(uid, from, ct))
        {
            plans.Remove(plan);
        }
    }
}

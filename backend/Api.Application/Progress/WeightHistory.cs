using Api.Entities;
using Api.Profile;
using Api.Time;

namespace Api.Progress;

/// <summary>
/// Writing <c>body_logs</c>, shared by §7.10.1 and by the profile form,
/// whose weight is a weighing too.
/// </summary>
///
/// <remarks>
/// <para>In the application layer now, reaching the database through
/// <see cref="IWeightLogRepository"/>. It used to call a controller for the
/// Step 1 recompute, which is the shape of dependency this refactor exists
/// to remove: the arithmetic is <c>ProfileFigures</c>, and both callers
/// reach it the same way.</para>
/// </remarks>
public static class WeightHistory
{
    /// <summary>
    /// Inserts the day's row or replaces its figure. Changes are tracked,
    /// not saved — the caller saves inside its own transaction.
    /// </summary>
    /// <param name="keepNote">
    /// The profile form has no note field; it must not wipe the note the
    /// user wrote with that morning's weighing.
    /// </param>
    public static async Task<(BodyLogs Row, bool Created)> WriteAsync(
        IWeightLogRepository logs, string uid, DateOnly day, decimal weight,
        string? note, bool keepNote, CancellationToken ct)
    {
        var row = await logs.FindAsync(uid, day, ct);
        if (row is null)
        {
            row = new BodyLogs
            {
                Id = Guid.NewGuid().ToString(),
                UserId = uid,
                LoggedOn = day,
                WeightKg = weight,
                Note = note,
                CreatedAt = Clock.Now,
            };
            logs.Add(row);
            return (row, true);
        }

        row.WeightKg = weight;
        if (!keepNote) row.Note = note;
        return (row, false);
    }

    /// <summary>
    /// Makes <paramref name="weight"/> the profile's current weight, and
    /// recomputes Step 1 from it, when <paramref name="day"/> is the latest
    /// weighing. Returns whether it did.
    /// </summary>
    public static async Task<bool> FollowAsync(
        IWeightLogRepository logs, HealthProfiles profile, DateOnly day,
        decimal weight, DateOnly today, CancellationToken ct)
    {
        if (await logs.HasWeighingAfterAsync(profile.UserId, day, ct))
        {
            return false;
        }

        profile.WeightKg = weight;
        profile.UpdatedAt = Clock.Now;
        var step1 = ProfileFigures.ComputeStep1(profile, today);
        profile.BmrKcal = ProfileFigures.Round(step1.BmrKcal);
        profile.TdeeKcal = ProfileFigures.Round(step1.TdeeKcal);
        profile.DailyCaloriesTarget =
            ProfileFigures.Round(step1.DailyCaloriesTarget);
        return true;
    }
}

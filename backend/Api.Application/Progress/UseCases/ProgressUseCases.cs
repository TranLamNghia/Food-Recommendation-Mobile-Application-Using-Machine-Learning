using Api.Abstractions;
using Api.Http;
using Api.Nutrition;
using Api.Planning;
using Api.Profile;
using Api.Time;

namespace Api.Progress;

/// <summary>Record a weighing — specification §7.10.1.</summary>
public sealed class LogWeight(
    IProfileRepository profiles,
    IWeightLogRepository logs,
    IMealPlanRepository plans,
    IUnitOfWork uow)
{
    /// <summary>
    /// <c>Created</c> says whether the day's row is new, so the transport
    /// can answer <c>201</c> rather than <c>200</c>.
    /// </summary>
    public sealed record Written(BodyLogResponse Body, bool Created);

    public async Task<UseCaseResult<Written>> HandleAsync(
        string uid, BodyLogRequest req, CancellationToken ct)
    {
        var today = Clock.Today;
        var day = req.LoggedOn ?? today;
        if (day > today)
        {
            return UseCaseError.Invalid(
                "loggedOn", "Không ghi cân nặng cho ngày chưa tới");
        }

        // The BMI needs a height, and the profile is the only place that has
        // one. A body log with nothing to measure it against is not what
        // §7.10.1 answers with, so the app is sent to the profile form.
        var profile = await profiles.FindAsync(uid, ct);
        if (profile is null)
        {
            return new UseCaseError(
                409, ErrorCode.ProfileRequired, "Chưa khai báo hồ sơ sức khỏe");
        }

        var weight = Math.Round(
            req.WeightKg!.Value, 2, MidpointRounding.AwayFromZero);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();

        await using var tx = await uow.BeginTransactionAsync(ct);

        var (row, created) = await WeightHistory.WriteAsync(
            logs, uid, day, weight, note, keepNote: false, ct);
        var oldTarget = profile.DailyCaloriesTarget;
        var updated = await WeightHistory.FollowAsync(
            logs, profile, day, weight, today, ct);
        if (profile.DailyCaloriesTarget != oldTarget)
        {
            // From TOMORROW, unlike the profile form: stepping on the scale
            // is a record of today, not a request to re-plan it.
            await UpcomingPlans.DiscardAsync(
                plans, uid, today.AddDays(1), ct);
        }

        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var bmi = Math.Round(
            NutritionTargets.Bmi(weight, profile.HeightCm), 2,
            MidpointRounding.AwayFromZero);
        return new Written(
            new BodyLogResponse
            {
                Id = row.Id,
                LoggedOn = row.LoggedOn,
                WeightKg = row.WeightKg,
                Bmi = bmi,
                BmiCategory = NutritionTargets.BmiCategory(bmi),
                Note = row.Note,
                ProfileUpdated = updated,
            },
            created);
    }
}

/// <summary>The progress report — specification §7.9.1.</summary>
public sealed class GetProgressReport(IProgressReader reader)
{
    public const int MaxRangeDays = 365;

    public async Task<UseCaseResult<ProgressResponse>> HandleAsync(
        string uid, DateOnly? from, DateOnly? to, string? groupBy,
        CancellationToken ct)
    {
        if (from is not { } start)
        {
            return UseCaseError.Invalid("from", "Thiếu ngày bắt đầu");
        }
        if (to is not { } end)
        {
            return UseCaseError.Invalid("to", "Thiếu ngày kết thúc");
        }
        if (end < start)
        {
            return UseCaseError.Invalid(
                "to", "Ngày kết thúc phải từ ngày bắt đầu trở đi");
        }
        if (end.DayNumber - start.DayNumber > MaxRangeDays)
        {
            return UseCaseError.Invalid(
                "to", $"Khoảng xem tối đa {MaxRangeDays} ngày");
        }
        var grouping = groupBy ?? "day";
        if (grouping is not ("day" or "week"))
        {
            return UseCaseError.Invalid(
                "groupBy", "groupBy phải là day hoặc week");
        }

        // Nothing after today is a day that happened. A plan already built
        // for tomorrow would otherwise count as a day of zero compliance.
        var today = Clock.Today;
        var last = end < today ? end : today;

        var facts = await reader.GatherAsync(uid, start, last, end, ct);
        return ProgressReport.Build(
            start, end, grouping, facts.Days, facts.Weights, facts.Feedbacks);
    }
}

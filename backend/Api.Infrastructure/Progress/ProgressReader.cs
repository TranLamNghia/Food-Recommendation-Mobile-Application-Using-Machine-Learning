using Api.Data;
using Api.Planning;
using Microsoft.EntityFrameworkCore;

namespace Api.Progress;

/// <inheritdoc cref="IProgressReader"/>
public sealed class ProgressReader(AppDbContext db) : IProgressReader
{
    public async Task<ProgressFacts> GatherAsync(
        string uid, DateOnly start, DateOnly last, DateOnly end,
        CancellationToken ct)
    {

        var profile = await db.HealthProfiles
            .Where(h => h.UserId == uid)
            .Select(h => new { h.DailyCaloriesTarget })
            .FirstOrDefaultAsync(ct);

        var plans = await db.MealPlans
            .Where(p => p.UserId == uid
                        && p.PlanDate >= start && p.PlanDate <= last)
            .Select(p => new { p.Id, p.PlanDate, p.TargetCaloriesKcal })
            .ToListAsync(ct);
        var planIds = plans.Select(p => p.Id).ToList();
        var items = await db.MealPlanItems
            .Where(i => planIds.Contains(i.MealPlanId))
            .Select(i => new { i.MealPlanId, i.MealType, i.FoodId })
            .ToListAsync(ct);

        var diary = await db.FoodDiary
            .Where(d => d.UserId == uid
                        && d.AteOn >= start && d.AteOn <= last)
            .Select(d => new
            {
                d.AteOn, d.MealType, d.FoodId, d.PortionMultiplier,
            })
            .ToListAsync(ct);
        var nutrition = await MealPlanMapper.NutritionByFood(
            db, diary.Select(d => d.FoodId).Distinct().ToList(), ct);

        var planByDay = plans.ToDictionary(p => p.PlanDate);
        var itemsByPlan = items.ToLookup(i => i.MealPlanId);
        var diaryByDay = diary.ToLookup(d => d.AteOn);

        var facts = new Dictionary<DateOnly, DayFacts>();
        foreach (var day in planByDay.Keys.Union(diaryByDay.Select(g => g.Key)))
        {
            var lines = diaryByDay[day].ToList();
            planByDay.TryGetValue(day, out var plan);
            var eaten = lines.Select(l => (l.MealType, l.FoodId)).ToHashSet();
            var suggested = plan is null ? null : itemsByPlan[plan.Id].ToList();

            facts[day] = new DayFacts
            {
                // A food with no nutrition row adds nothing, the rule
                // §7.7.1's day total already follows.
                Consumed = lines.Sum(l =>
                    nutrition.TryGetValue(l.FoodId, out var n)
                        ? n.CaloriesKcal * l.PortionMultiplier
                        : 0m),
                LoggedMeals = lines.Select(l => l.MealType).Distinct().Count(),
                Target = plan?.TargetCaloriesKcal
                         ?? (decimal?)profile?.DailyCaloriesTarget,
                Suggested = suggested?.Count,
                Hit = suggested?.Count(
                    i => eaten.Contains((i.MealType, i.FoodId))) ?? 0,
            };
        }

        var weights = await db.BodyLogs
            .Where(b => b.UserId == uid
                        && b.LoggedOn >= start && b.LoggedOn <= end)
            .OrderBy(b => b.LoggedOn)
            .Select(b => new WeightPointDto
            {
                Date = b.LoggedOn,
                WeightKg = b.WeightKg,
            })
            .ToListAsync(ct);

        var since = start.ToDateTime(TimeOnly.MinValue);
        var until = end.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var feedbacks = await db.Feedbacks.CountAsync(
            f => f.UserId == uid && f.CreatedAt >= since && f.CreatedAt < until,
            ct);

        return new ProgressFacts(facts, weights, feedbacks);
    }
}

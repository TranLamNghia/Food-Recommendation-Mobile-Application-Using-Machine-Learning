using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Api.Ml;
using Api.Nutrition;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Api.Diary;

/// <summary>
/// The three figures a day summary needs that are not simple sums over the
/// diary: condition thresholds, micronutrients, and how closely the day
/// followed its plan.
/// </summary>
///
/// <remarks>
/// <para>Lifted out of <see cref="FoodDiaryController"/>, which was 915
/// lines for five endpoints. These three methods were a fifth of it, and
/// none of them is controller work: no request is read, no status code is
/// chosen, nothing is refused. They query, they compute, they hand back a
/// DTO — which is what <c>FoodCardReader</c> and <c>MealPlanMapper</c>
/// already do for their own slices.</para>
///
/// <para>The hard-won behaviour travels with them unchanged. Chiefly:
/// <see cref="ConditionLimitsAsync"/> returns <c>null</c>, never an empty
/// list, when the ML service cannot be reached — empty means "no condition
/// sets a threshold", and showing that to a hypertensive user whose
/// thresholds merely failed to load would be telling them there is nothing
/// to watch.</para>
/// </remarks>
public static class DiarySummaryReader
{

    /// <summary>
    /// The day's per-day thresholds, or <c>null</c> when the ML service
    /// could not be asked.
    ///
    /// <para><b>A failure here does not fail the summary.</b> Everything
    /// else in the answer is this backend's own arithmetic over
    /// <c>food_diary</c>, and it is correct whether or not the thresholds
    /// arrived. Returning <c>503</c> for the whole day because one figure is
    /// missing would take away the figures that are not.</para>
    ///
    /// <para>But it returns <c>null</c>, never an empty list. Empty means
    /// "no condition sets a threshold", and a screen can honestly show
    /// nothing for it. <c>null</c> means nobody knows, and a screen showing
    /// nothing for THAT would be telling a hypertensive user there is
    /// nothing to watch.</para>
    /// </summary>
    public static async Task<List<ConditionLimitDto>?> ConditionLimitsAsync(
        IMlClient ml, ILogger log,
        string uid, DateOnly day, CancellationToken ct)
    {
        var answer = await ml.DailyLimitsAsync(
            new MlDailyLimitsRequest
            {
                UserId = uid,
                Date = day.ToString("yyyy-MM-dd"),
            },
            ct);

        if (!answer.Ok)
        {
            log.LogWarning(
                "The day summary of {Day} for {User} has no condition "
                + "thresholds: {Detail}. The rest of the figures stand.",
                day, uid, answer.Failure!.Detail);
            return null;
        }

        return answer.Required.Limits
            .Select(limit =>
            {
                var threshold = (decimal)limit.Threshold;
                var eaten = (decimal)limit.Eaten;
                var planned = (decimal)limit.Planned;
                return new ConditionLimitDto
                {
                    Condition = limit.Condition,
                    Nutrient = limit.Nutrient,
                    Comparator = limit.Comparator,
                    Threshold = Figures.Round2(threshold),
                    Eaten = Figures.Round2(eaten),
                    Planned = Figures.Round2(planned),
                    // Not clamped. A negative figure is the screen's whole
                    // reason to exist on a day the limit was passed.
                    Remaining = Figures.Round2(threshold - eaten - planned),
                    MissingServings =
                        limit.MissingEaten + limit.MissingPlanned,
                    IsHard = limit.IsHard,
                    EvidenceLevel = limit.EvidenceLevel,
                    Note = limit.Note,
                };
            })
            .ToList();
    }

    /// <summary>
    /// The <c>rda_reference.qualifier</c> read for a nutrient the source
    /// splits: iron at 10 % bioavailability ("trung bình"), zinc at medium
    /// absorption ("vừa"). See <see cref="MicronutrientsAsync"/>.
    /// </summary>
    internal static readonly string[] DefaultQualifiers =
        ["bioavail_10pct", "absorb_medium"];

    /// <summary>
    /// Every nutrient with a recommended intake for this user, other than
    /// the four already in <c>targets</c>.
    ///
    /// <para>The list is driven by <c>rda_reference</c> rather than by a
    /// hard-coded set of micronutrients, so loading more of the source
    /// document widens this screen without a code change.</para>
    ///
    /// <para><b>Iron and zinc are read at the middle of their axis.</b> The
    /// source gives iron by dietary bioavailability (10 % and 15 %) and zinc
    /// by absorption (low, medium, high) — two different axes, which is why
    /// the schema keeps each label verbatim instead of ranking them. Which
    /// row applies depends on how much meat, fish and vitamin C the user's
    /// diet holds, and the app does not know that; the middle row of each
    /// axis (<see cref="DefaultQualifiers"/>) is the assumption that is
    /// least wrong in both directions. No figure is converted: each value
    /// shown is one the document prints.</para>
    /// </summary>
    public static async Task<List<MicronutrientDto>> MicronutrientsAsync(
        AppDbContext db,
        HealthProfiles profile,
        DateOnly day,
        List<FoodDiary> rows,
        Dictionary<string, FoodNutrition> nutrition,
        CancellationToken ct)
    {
        // The age the user was on the day being summarised, not today: a
        // summary of last year's diary belongs to last year's age band.
        var age = NutritionTargets.Age(profile.DateOfBirth, day);

        var reference = await db.RdaReference
            .Where(r => (r.Qualifier == null
                         // Enumerable.Contains named outright: C# 14 binds
                         // `array.Contains` to the ReadOnlySpan overload,
                         // which EF cannot translate (a 500 at run time).
                         || Enumerable.Contains(DefaultQualifiers, r.Qualifier))
                        && (r.Gender == profile.Gender || r.Gender == "all")
                        && r.AgeMin <= age && age <= r.AgeMax)
            .ToListAsync(ct);

        var result = new List<MicronutrientDto>();
        foreach (var group in reference.GroupBy(r => r.Nutrient))
        {
            var nutrient = group.Key;
            if (NutrientAmounts.IsMacro(nutrient)
                || !NutrientAmounts.Vocabulary.ContainsKey(nutrient))
            {
                continue;
            }

            // A sex-specific row wins over an `all` row covering the same
            // age, which is how the source states the figures that differ
            // between men and women.
            var rda = group
                .OrderBy(r => r.Gender == "all" ? 1 : 0)
                .ThenBy(r => r.AgeMax - r.AgeMin)
                .First();

            var consumed = rows.Sum(r =>
                nutrition.TryGetValue(r.FoodId, out var n)
                    ? (NutrientAmounts.Of(nutrient, n) ?? 0m)
                      * r.PortionMultiplier
                    : 0m);

            result.Add(new MicronutrientDto
            {
                Nutrient = nutrient,
                NameVi = NutrientLabels.Name(nutrient),
                Consumed = Figures.Round2(consumed),
                Rda = rda.RdaValue,
                Pct = Figures.Pct(consumed, rda.RdaValue),
                Unit = rda.Unit,
            });
        }

        return result
            .OrderBy(m => m.Nutrient, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// §8.4's compliance figure, narrowed to one day: of the dishes the plan
    /// suggested, how many have a diary line on the natural key.
    /// </summary>
    public static async Task<PlanComplianceDto> ComplianceAsync(
        AppDbContext db,
        string uid, DateOnly day, MealPlans? plan, CancellationToken ct)
    {
        if (plan is null)
        {
            return new PlanComplianceDto
            {
                SuggestedItems = 0,
                EatenItems = 0,
                CompliancePct = null,
            };
        }

        var items = await db.MealPlanItems
            .Where(i => i.MealPlanId == plan.Id)
            .Select(i => new { i.MealType, i.FoodId })
            .ToListAsync(ct);

        var eatenKeys = await db.FoodDiary
            .Where(d => d.UserId == uid && d.AteOn == day)
            .Select(d => new { d.MealType, d.FoodId })
            .ToListAsync(ct);

        var eaten = eatenKeys
            .Select(k => (k.MealType, k.FoodId))
            .ToHashSet();

        var hit = items.Count(i => eaten.Contains((i.MealType, i.FoodId)));

        return new PlanComplianceDto
        {
            SuggestedItems = items.Count,
            EatenItems = hit,
            CompliancePct = items.Count == 0
                ? null
                : Figures.Round2(100m * hit / items.Count),
        };
    }
}

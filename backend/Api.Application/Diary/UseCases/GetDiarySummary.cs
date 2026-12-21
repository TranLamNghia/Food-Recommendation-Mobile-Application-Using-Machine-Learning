using Api.Abstractions;
using Api.Http;
using Api.Nutrition;
using Api.Planning;
using Api.Profile;

namespace Api.Diary;

/// <summary>The day against its limits — specification §7.7.5.</summary>
public sealed class GetDiarySummary(
    IDiaryRepository diary,
    IDiarySummaryReader summary,
    IProfileRepository profiles)
{
    public async Task<UseCaseResult<DiarySummaryResponse>> HandleAsync(
        string uid, DateOnly? date, CancellationToken ct)
    {
        if (date is not { } day)
        {
            return UseCaseError.Invalid("date", "Thiếu ngày cần tổng kết");
        }

        var profile = await profiles.FindAsync(uid, ct);
        if (profile is null)
        {
            return new UseCaseError(
                409, ErrorCode.ProfileRequired,
                "Chưa khai báo hồ sơ sức khỏe");
        }

        var plan = await diary.PlanOnAsync(uid, day, ct);

        // The limits are READ, not recomputed. A plan for the day carries
        // the snapshot taken when it was generated, which is what actually
        // applied; without one, the three stored `health_profiles` columns
        // are the user's current limits. Recomputing from height and weight
        // would answer a past day with today's body.
        MacrosDto targets;
        if (plan is not null)
        {
            targets = new MacrosDto
            {
                CaloriesKcal = plan.TargetCaloriesKcal,
                ProteinG = plan.TargetProteinG,
                CarbsG = plan.TargetCarbsG,
                FatG = plan.TargetFatG,
            };
        }
        else if (profile.DailyCaloriesTarget is { } stored)
        {
            // Only the grams are derived, from the stored percentages and
            // the Atwater factors that `NutritionTargets` already holds —
            // the schema keeps the split as three percentages and no gram
            // column exists to read.
            targets = new MacrosDto
            {
                CaloriesKcal = stored,
                ProteinG = NutritionTargets.Grams(
                    stored, profile.TargetProteinPct,
                    NutritionTargets.KcalPerGramProtein),
                CarbsG = NutritionTargets.Grams(
                    stored, profile.TargetCarbsPct,
                    NutritionTargets.KcalPerGramCarbs),
                FatG = NutritionTargets.Grams(
                    stored, profile.TargetFatPct,
                    NutritionTargets.KcalPerGramFat),
            };
        }
        else
        {
            // The profile exists but Step 1 has never run for it, so there
            // is no limit to measure the day against. Same code as a missing
            // profile: §4 sends the user to the same screen.
            return new UseCaseError(
                409, ErrorCode.ProfileRequired,
                "Hồ sơ sức khỏe chưa có hạn mức năng lượng");
        }

        var rows = await diary.LinesOnAsync(uid, day, ct);

        var nutrition = await diary.NutritionByFoodAsync(
            rows.Select(r => r.FoodId).ToList(), ct);

        decimal Eaten(string nutrient)
            => rows.Sum(r =>
                nutrition.TryGetValue(r.FoodId, out var n)
                    ? (NutrientAmounts.Of(nutrient, n) ?? 0m)
                      * r.PortionMultiplier
                    : 0m);

        var consumed = new MacrosDto
        {
            CaloriesKcal = Figures.Round2(Eaten("calories_kcal")),
            ProteinG = Figures.Round2(Eaten("protein_g")),
            CarbsG = Figures.Round2(Eaten("carbs_g")),
            FatG = Figures.Round2(Eaten("fat_g")),
        };

        var byMeal = Enums.MealType
            .Select(meal => new MealEnergyDto
            {
                MealType = meal,
                CaloriesKcal = Figures.Round2(rows
                    .Where(r => r.MealType == meal)
                    .Sum(r => nutrition.TryGetValue(r.FoodId, out var n)
                        ? n.CaloriesKcal * r.PortionMultiplier
                        : 0m)),
                TargetCaloriesKcal = (int)Math.Round(
                    targets.CaloriesKcal * NutritionTargets.MealShare[meal],
                    MidpointRounding.AwayFromZero),
            })
            .ToList();

        return new DiarySummaryResponse
        {
            Date = day,
            Targets = targets,
            Consumed = consumed,
            Remaining = new MacrosDto
            {
                CaloriesKcal = Figures.Round2(
                    targets.CaloriesKcal - consumed.CaloriesKcal),
                ProteinG = Figures.Round2(targets.ProteinG - consumed.ProteinG),
                CarbsG = Figures.Round2(targets.CarbsG - consumed.CarbsG),
                FatG = Figures.Round2(targets.FatG - consumed.FatG),
            },
            ProgressPct = new ProgressPctDto
            {
                Calories = Figures.Pct(consumed.CaloriesKcal, targets.CaloriesKcal),
                Protein = Figures.Pct(consumed.ProteinG, targets.ProteinG),
                Carbs = Figures.Pct(consumed.CarbsG, targets.CarbsG),
                Fat = Figures.Pct(consumed.FatG, targets.FatG),
            },
            ByMeal = byMeal,
            Micronutrients = await summary.MicronutrientsAsync(
                profile, day, rows, nutrition, ct),
            PlanCompliance = await summary.ComplianceAsync(uid, day, plan, ct),
            ConditionLimits = await summary.ConditionLimitsAsync(uid, day, ct),
        };
    }
}

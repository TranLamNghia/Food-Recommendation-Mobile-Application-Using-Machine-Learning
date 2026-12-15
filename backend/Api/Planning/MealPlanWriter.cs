using Api.Data;
using Api.Entities;
using Api.Ml;
using Api.Nutrition;

namespace Api.Planning;

/// <summary>
/// Turning step 4's answer into rows, and into the violation list a screen
/// can read.
/// </summary>
///
/// <remarks>
/// Neither of these is controller work: no request is read, no status code
/// is chosen, nothing is refused. They were the two pieces of
/// <see cref="MealPlanController"/> that could leave without taking an
/// HTTP decision with them — the larger methods around them genuinely are
/// orchestration, and moving those would have relocated the coupling
/// rather than removed it.
/// </remarks>
public static class MealPlanWriter
{
    /// <summary>
    /// Adds the <c>meal_plan_items</c> rows for <paramref name="meals"/>.
    /// Does not save: the caller is inside the transaction that also writes
    /// the plan's totals.
    /// </summary>
    public static void WriteItems(
        AppDbContext db,
        MealPlans plan,
        MlPlanResponse result,
        IReadOnlyCollection<string> meals,
        DateTime now)
    {
        foreach (var meal in result.Meals.Where(m => meals.Contains(m.MealType)))
        {
            foreach (var item in meal.Items)
            {
                db.MealPlanItems.Add(new MealPlanItems
                {
                    Id = Guid.NewGuid().ToString(),
                    MealPlanId = plan.Id,
                    FoodId = item.FoodId,
                    MealType = meal.MealType,
                    // Taken from the answer rather than hard-coded to 1.00.
                    // Step 4 chooses dishes and not portions, so it is 1.00
                    // for everything it picks; reading the field keeps that
                    // a fact about the answer instead of an assumption, and
                    // the energy check in GenerateAsync is what reports a
                    // disagreement.
                    PortionMultiplier = Math.Clamp(
                        Math.Round((decimal)item.Portion, 2,
                                   MidpointRounding.AwayFromZero),
                        0.1m, 5m),
                    PredictedScore = Math.Round(
                        (decimal)item.PredictedScore, 4,
                        MidpointRounding.AwayFromZero),
                    Status = MealItemStatus.Suggested,
                    ExplorationDelta = item.ExplorationDelta is { } d
                        ? Math.Round((decimal)d, 3,
                                     MidpointRounding.AwayFromZero)
                        : null,
                    Position = (byte)Math.Clamp(item.Position, 0, 255),
                    CreatedAt = now,
                });
            }
        }
    }

    public static List<NutrientViolationDto> Violations(
        MlPlanResponse result)
        => result.NutrientViolations
            .Select(v => new NutrientViolationDto
            {
                Nutrient = v.Nutrient,
                Comparator = v.Comparator,
                Threshold = Figures.Round2(v.Threshold),
                Actual = Figures.Round2(v.Actual),
                Condition = v.Condition,
            })
            .ToList();
}

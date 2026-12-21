using Api.Catalogue;
using Api.Ml;
using Api.Nutrition;

namespace Api.Planning;

/// <summary>
/// The two pure pieces of §7.6 mapping: a dish as a plan line shows it,
/// and grams read as a multiple of a serving.
///
/// <para>In the application layer because neither touches a database.
/// Four slices use them, and a second copy of the portion rule would
/// disagree with <c>chk_diary_portion</c> without anything saying so.</para>
/// </summary>
public static class MealPlanFigures
{
    /// <summary>
    /// The ±10 % band the proposal commits a day's energy to.
    /// </summary>
    public const decimal ToleranceP = 10m;

    /// <summary>
    /// The day-level nutrient thresholds the ML service reports as broken.
    ///
    /// <para>Listed rather than withheld: a plan that breaches a soft
    /// threshold is still the best day that could be assembled, and hiding
    /// the breach would be the dishonest option.</para>
    /// </summary>
    public static List<NutrientViolationDto> Violations(MlPlanResponse result)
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

    /// <summary>
    /// <c>portion_multiplier</c> for a dish asked for in grams, clamped to
    /// what <c>chk_item_portion</c> allows.
    ///
    /// <para>Returns <c>null</c> when the request is outside 0.1 to 5
    /// servings. Clamping silently would serve a different amount than the
    /// user asked for while reporting success — and the amount is what the
    /// whole energy calculation rests on.</para>
    /// </summary>
    public static decimal? PortionFromGrams(int grams, int servingSizeG)
    {
        if (servingSizeG <= 0)
        {
            return null;
        }
        var multiplier = Math.Round(
            (decimal)grams / servingSizeG, 2, MidpointRounding.AwayFromZero);
        return multiplier is < 0.1m or > 5m ? null : multiplier;
    }

    public static FoodBriefDto Brief(
        string foodId, Dictionary<string, FoodCard> cards)
        => cards.TryGetValue(foodId, out var c)
            ? new FoodBriefDto
            {
                Id = c.Id,
                Name = c.Name,
                ImageUrl = c.ImageUrl,
                CategoryName = c.CategoryName,
                DishRole = c.DishRole,
                CaloriesKcal = c.CaloriesKcal,
            }
            // The id alone, rather than an exception: a food deactivated
            // after the plan was built still has to come back, because the
            // user is looking at a plan that contains it.
            : new FoodBriefDto { Id = foodId };
}

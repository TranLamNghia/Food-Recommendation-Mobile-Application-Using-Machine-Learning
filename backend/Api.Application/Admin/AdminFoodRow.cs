using Api.Entities;

namespace Api.Admin;

/// <summary>
/// One dish as §7.11.1, §7.11.9 and §7.11.2 all send it, and the list of
/// nutrients a dish is missing.
///
/// <para>In the application layer because three endpoints answer with the
/// same shape, and a second copy of a mapping is the thing that
/// drifts.</para>
/// </summary>
public static class AdminFoodRow
{
    /// <summary>
    /// The <c>food_nutrition</c> columns that may be <c>NULL</c>, by schema
    /// name, paired with how to read each one off the row.
    ///
    /// <para>The three macros are absent on purpose: <c>protein_g</c>,
    /// <c>carbs_g</c> and <c>fat_g</c> are <c>NOT NULL DEFAULT 0</c>, so
    /// they are never missing — they are only ever 0, which no hard rule
    /// reads. Listing them would put "missing" beside a column that cannot
    /// be.</para>
    /// </summary>
    private static readonly (string Column, Func<FoodNutrition, decimal?> Read)[]
        NullableNutrients =
        [
            ("fiber_g", n => n.FiberG),
            ("sugar_g", n => n.SugarG),
            ("sodium_mg", n => n.SodiumMg),
            ("cholesterol_mg", n => n.CholesterolMg),
            ("purine_mg", n => n.PurineMg),
            ("calcium_mg", n => n.CalciumMg),
            ("iron_mg", n => n.IronMg),
            ("zinc_mg", n => n.ZincMg),
            ("vitamin_a_mcg", n => n.VitaminAMcg),
            ("vitamin_c_mg", n => n.VitaminCMg),
        ];

    /// <summary>
    /// One dish as §7.11.1 sends it. Shared with <c>POST</c> and
    /// <c>PUT</c>, which answer with the same shape.
    /// </summary>
    public static AdminFoodListItemDto Row(
        Foods food, string categoryName, FoodNutrition? n)
        => new()
        {
            Id = food.Id,
            Name = food.Name,
            CategoryId = food.CategoryId,
            CategoryName = categoryName,
            DishRole = food.DishRole,
            SpiceLevel = food.SpiceLevel,
            IsActive = food.IsActive,
            OwnerId = food.OwnerId,
            ImageUrl = food.ImageUrl,
            ServingSizeG = n is null ? null : n.ServingSizeG,
            CaloriesKcal = n?.CaloriesKcal,
            MissingNutrients = Missing(n),
        };

    /// <summary>
    /// The <c>NULL</c> nutrition columns of one dish. No row at all reports
    /// every column, because that is the same gap in a worse form.
    /// </summary>
    public static List<string> Missing(FoodNutrition? n)
        => n is null
            ? [.. NullableNutrients.Select(x => x.Column)]
            : [.. NullableNutrients.Where(x => x.Read(n) is null)
                                   .Select(x => x.Column)];
}

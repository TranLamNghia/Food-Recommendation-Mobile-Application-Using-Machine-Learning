using Api.Entities;

namespace Api.Admin;

/// <summary>
/// The two pure pieces of §7.11: trimming an optional string to
/// <c>null</c>, and which feature-vector inputs an edit changes.
/// </summary>
public static class AdminFoodRules
{
    /// <summary>
    /// Blank becomes <c>null</c>. Blank clears the photo, which is the
    /// only way to take one off a dish: §7.11.2 replaces the whole
    /// record, so a field left out of the body is a field being set to
    /// nothing.
    /// </summary>
    public static string? Trimmed(string? v)
        => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    /// Which feature-vector inputs this request changes — the §7.11.2
    /// warning, worked out by comparing old against new.
    ///
    /// <para>Seven of the twenty dimensions read these columns, plus the
    /// category one-hot block. The list is explicit rather than "anything
    /// touching food_nutrition", because <c>cholesterol_mg</c>,
    /// <c>calcium_mg</c>, <c>iron_mg</c>, <c>zinc_mg</c> and the two
    /// vitamins are <b>not</b> in the vector: flagging those would make the
    /// warning fire on edits that cannot change a score, and a warning that
    /// fires too often is one nobody rebuilds for.</para>
    /// </summary>
    public static List<string> VectorInputsChanged(
        Foods food, FoodNutrition? old, AdminFoodUpdateRequest req)
    {
        var changed = new List<string>();
        var n = req.Nutrition!;

        if (food.CategoryId != req.CategoryId)
        {
            // The category is a one-hot block, and it also carries the
            // cooking method — `Món chiên rán` IS fried — so moving a dish
            // between categories moves it in the vector twice over.
            changed.Add("category_id");
        }
        if (food.SpiceLevel != (byte)(req.SpiceLevel ?? 0))
        {
            changed.Add("spice_level");
        }

        if (old is null)
        {
            // No row before means every figure the vector reads is new.
            changed.AddRange(
                ["serving_size_g", "calories_kcal", "protein_g", "carbs_g",
                 "fat_g", "sugar_g", "sodium_mg", "fiber_g"]);
            return changed;
        }

        if (old.ServingSizeG != (ushort)req.ServingSizeG!.Value)
        {
            // Not a nutrient, but the denominator of the sweetness
            // dimension (`sugar_g / serving_size_g`), so it moves the vector
            // even when every gram figure stays the same.
            changed.Add("serving_size_g");
        }
        if (old.CaloriesKcal != n.Calories!.Value) changed.Add("calories_kcal");
        if (old.ProteinG != (n.ProteinG ?? 0)) changed.Add("protein_g");
        if (old.CarbsG != (n.CarbsG ?? 0)) changed.Add("carbs_g");
        if (old.FatG != (n.FatG ?? 0)) changed.Add("fat_g");
        if (old.SugarG != n.SugarG) changed.Add("sugar_g");
        if (old.SodiumMg != n.SodiumMg) changed.Add("sodium_mg");
        if (old.FiberG != n.FiberG) changed.Add("fiber_g");

        return changed;
    }
}

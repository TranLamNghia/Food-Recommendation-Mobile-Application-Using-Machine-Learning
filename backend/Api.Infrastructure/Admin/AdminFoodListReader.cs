using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <summary>
/// The catalogue query behind <c>GET /admin/foods</c> — specification
/// §7.11.1 — and the row mapping its three sibling endpoints share.
/// </summary>
///
/// <remarks>
/// <para>Lifted out of <see cref="AdminFoodController"/>, which was 561
/// lines. Validation and the status codes stayed there; this holds the part
/// that only reads.</para>
///
/// <para><see cref="Row"/> is here and not there because <c>POST</c> and
/// <c>PUT</c> return the same shape as the list does, and a second copy of
/// a mapping is the thing that drifts.</para>
///
/// <para>Every query is <c>AsNoTracking</c>, as it was in the controller:
/// this screen never writes through what it reads.</para>
/// </remarks>
public static class AdminFoodListReader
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
    /// One page of the catalogue, filtered for editing.
    /// </summary>
    public static async Task<AdminFoodPageResponse> PageAsync(
        AppDbContext db,
        string? categoryId,
        string? dishRole,
        bool? isActive,
        bool? hasMissingNutrition,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        // `isActive` is NOT defaulted to true. The browse list hides retired
        // dishes because a user has no use for them; this screen exists to
        // find them, and a default would hide the dishes most likely to need
        // attention.
        var foods = db.Foods.AsNoTracking();
        if (categoryId is not null)
        {
            foods = foods.Where(f => f.CategoryId == categoryId);
        }
        if (dishRole is not null)
        {
            foods = foods.Where(f => f.DishRole == dishRole);
        }
        if (isActive is not null)
        {
            foods = foods.Where(f => f.IsActive == isActive);
        }

        // A LEFT join: a dish with no `food_nutrition` row at all has to
        // appear, and appear as the worst case rather than vanish. An inner
        // join would drop exactly the records this screen is for.
        var rows =
            from f in foods
            join c in db.FoodCategories.AsNoTracking()
                on f.CategoryId equals c.Id
            join n in db.FoodNutrition.AsNoTracking()
                on f.Id equals n.FoodId into nn
            from n in nn.DefaultIfEmpty()
            select new { Food = f, CategoryName = c.Name, Nutrition = n };

        if (hasMissingNutrition is true)
        {
            rows = rows.Where(x =>
                x.Nutrition == null
                || x.Nutrition.FiberG == null
                || x.Nutrition.SugarG == null
                || x.Nutrition.SodiumMg == null
                || x.Nutrition.CholesterolMg == null
                || x.Nutrition.PurineMg == null
                || x.Nutrition.CalciumMg == null
                || x.Nutrition.IronMg == null
                || x.Nutrition.ZincMg == null
                || x.Nutrition.VitaminAMcg == null
                || x.Nutrition.VitaminCMg == null);
        }
        else if (hasMissingNutrition is false)
        {
            rows = rows.Where(x =>
                x.Nutrition != null
                && x.Nutrition.FiberG != null
                && x.Nutrition.SugarG != null
                && x.Nutrition.SodiumMg != null
                && x.Nutrition.CholesterolMg != null
                && x.Nutrition.PurineMg != null
                && x.Nutrition.CalciumMg != null
                && x.Nutrition.IronMg != null
                && x.Nutrition.ZincMg != null
                && x.Nutrition.VitaminAMcg != null
                && x.Nutrition.VitaminCMg != null);
        }

        var total = await rows.CountAsync(ct);

        var page_ = await rows
            // Name then id, for the same reason the browse list does it:
            // without the tie-break two dishes of the same name can swap
            // between pages and one is never seen.
            .OrderBy(x => x.Food.Name)
            .ThenBy(x => x.Food.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new AdminFoodPageResponse
        {
            Items = [.. page_.Select(x => Row(x.Food, x.CategoryName, x.Nutrition))],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        };
    }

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

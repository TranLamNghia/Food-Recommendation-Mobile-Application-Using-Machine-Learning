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
public sealed class AdminFoodRepository(AppDbContext db)
    : IAdminFoodRepository
{

    /// <summary>
    /// One page of the catalogue, filtered for editing.
    /// </summary>
    public async Task<AdminFoodPageResponse> PageAsync(
        string? q,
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
        //
        // The SHARED catalogue only: a dish somebody typed in for themselves
        // is their data, and §7.11.2 would refuse to edit it anyway.
        var foods = db.Foods.AsNoTracking().Where(f => f.OwnerId == null);
        if (q is not null)
        {
            // The column's collation ignores case and accents, so "pho bo"
            // finds "Phở bò".
            foods = foods.Where(f => f.Name.Contains(q));
        }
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
            Items = [.. page_.Select(x => AdminFoodRow.Row(x.Food, x.CategoryName, x.Nutrition))],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        };
    }

    public Task<FoodCategories?> FindCategoryAsync(
        string categoryId, CancellationToken ct)
        => db.FoodCategories.FirstOrDefaultAsync(c => c.Id == categoryId, ct);

    public async Task<List<uint>> KnownTagIdsAsync(
        IReadOnlyCollection<uint> tagIds, CancellationToken ct)
        => await db.Tags
            .Where(t => tagIds.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(ct);

    public Task<bool> SharedNameTakenAsync(
        string name, CancellationToken ct, string? exceptId = null)
        => db.Foods.AnyAsync(
            f => f.OwnerId == null && f.Name == name && f.Id != exceptId, ct);

    public Task<Foods?> FindAsync(string id, CancellationToken ct)
        => db.Foods.FirstOrDefaultAsync(f => f.Id == id, ct);

    public Task<FoodNutrition?> NutritionAsync(
        string foodId, CancellationToken ct)
        => db.FoodNutrition.FirstOrDefaultAsync(n => n.FoodId == foodId, ct);

    public async Task<List<FoodTags>> TagsOfAsync(
        string foodId, CancellationToken ct)
        => await db.FoodTags.Where(ft => ft.FoodId == foodId).ToListAsync(ct);

    public void Add(Foods food) => db.Foods.Add(food);
    public void Add(FoodNutrition nutrition) => db.FoodNutrition.Add(nutrition);
    public void Add(FoodTags tag) => db.FoodTags.Add(tag);
    public void RemoveTags(IEnumerable<FoodTags> tags)
        => db.FoodTags.RemoveRange(tags);
}

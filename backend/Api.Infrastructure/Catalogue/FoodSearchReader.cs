using Api.Data;
using Api.Planning;
using Microsoft.EntityFrameworkCore;

namespace Api.Catalogue;

/// <summary>
/// The browse-and-search query behind <c>GET /api/v1/foods</c> —
/// specification §7.5.1.
/// </summary>
///
/// <remarks>
/// <para>Lifted out of <see cref="FoodController"/> for the reason
/// <c>DiarySummaryReader</c> and <c>FoodCardReader</c> were: none of it is
/// controller work. By the time it runs, the request has been validated and
/// the ML service has already answered which dishes this user may eat. What
/// is left reads rows and shapes a page of them — no status code is chosen
/// and nothing is refused.</para>
///
/// <para><b>It takes <c>AppDbContext</c> and nothing is hidden behind an
/// interface.</b> That is deliberate. The query below pages BEFORE it
/// projects, and the projection carries a correlated subquery for the
/// user's bookmark — both of which MySQL evaluates. A repository returning
/// materialised rows would turn the second one into one query per food on
/// the page, so the abstraction would cost a hundred round trips to hide a
/// dependency this project is not trying to remove.</para>
/// </remarks>
public static class FoodSearchReader
{
    /// <summary>
    /// Everything §7.5.1 lets a caller narrow the catalogue by, already
    /// validated by the controller.
    /// </summary>
    public sealed record Filters(
        string? Q,
        string? CategoryId,
        string? MealType,
        string? DishRole,
        decimal? MaxCalories,
        string? Mark,
        bool ExcludeUnsafe,
        int Page,
        int PageSize);

    /// <summary>
    /// One page of the catalogue this user can see.
    /// </summary>
    /// <param name="safeIds">
    /// The foods this user may <b>eat</b>, from
    /// <c>FoodController.EdibleIds</c> — not simply the ML service's
    /// <c>safeFoodIds</c>, because a dish the user merely asked not to be
    /// suggested is still safe to eat.
    /// </param>
    public static async Task<FoodPageResponse> PageAsync(
        AppDbContext db,
        string uid,
        HashSet<string> safeIds,
        Filters filters,
        CancellationToken ct)
    {
        var (q, categoryId, mealType, dishRole, maxCalories, mark,
             excludeUnsafe, page, pageSize) = filters;

        var rows = db.Foods
            .Where(f => f.IsActive
                        && (f.OwnerId == null || f.OwnerId == uid));

        if (!string.IsNullOrWhiteSpace(q))
        {
            // `Contains` becomes `LIKE '%…%'`. Whether it matches across
            // diacritics is the column's collation's business, not this
            // layer's: `utf8mb4_unicode_ci` treats "pho" and "phở" as equal,
            // which is what a user typing without tone marks expects.
            var needle = q.Trim();
            rows = rows.Where(f => f.Name.Contains(needle));
        }
        if (!string.IsNullOrWhiteSpace(categoryId))
        {
            rows = rows.Where(f => f.CategoryId == categoryId);
        }
        if (dishRole is not null)
        {
            rows = rows.Where(f => f.DishRole == dishRole);
        }
        if (mealType is not null)
        {
            // The roles that meal can hold, from `Api.Planning.MealStructure`
            // — a mirror of the ML service's `MEAL_STRUCTURE` that section 15
            // of tools/check/check_step4.py compares against it.
            // `.ToList()` is not decoration. With a `string[]`, overload
            // resolution inside the query picks
            // `MemoryExtensions.Contains(ReadOnlySpan<T>, T)` instead of
            // `Enumerable.Contains`, and EF Core throws while translating —
            // a TypeLoadException about ReadOnlySpan, which says nothing
            // about meals. A List has only the LINQ overload.
            var roles = MealStructure.For(mealType).ToList();
            rows = rows.Where(f => roles.Contains(f.DishRole));
        }
        if (mark is not null)
        {
            // `EXISTS`, not a join: a food has at most one mark, and a join
            // would still have to be left-outer for the unfiltered case, so
            // the two shapes would differ for no gain.
            rows = rows.Where(f => db.UserFoodMarks.Any(
                m => m.UserId == uid && m.FoodId == f.Id && m.Kind == mark));
        }
        if (excludeUnsafe)
        {
            rows = rows.Where(f => safeIds.Contains(f.Id));
        }

        var joined = rows
            .Join(db.FoodNutrition, f => f.Id, n => n.FoodId,
                  (f, n) => new { Food = f, Nutrition = n })
            .Join(db.FoodCategories, x => x.Food.CategoryId, c => c.Id,
                  (x, c) => new
                  {
                      x.Food.Id,
                      x.Food.Name,
                      x.Food.ImageUrl,
                      CategoryName = c.Name,
                      x.Food.DishRole,
                      x.Food.SpiceLevel,
                      x.Nutrition.CaloriesKcal,
                      x.Nutrition.ServingSizeG,
                  });

        if (maxCalories is { } cap)
        {
            joined = joined.Where(x => x.CaloriesKcal <= cap);
        }

        var total = await joined.CountAsync(ct);

        var items = await joined
            // By name, then by id: without the second key two foods with the
            // same name could swap places between page 1 and page 2, and one
            // of them would never be seen.
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new FoodListItemDto
            {
                Id = x.Id,
                Name = x.Name,
                ImageUrl = x.ImageUrl,
                CategoryName = x.CategoryName,
                DishRole = x.DishRole,
                SpiceLevel = x.SpiceLevel,
                CaloriesKcal = x.CaloriesKcal,
                ServingSizeG = x.ServingSizeG,
                IsSafeForUser = safeIds.Contains(x.Id),
                // A correlated subquery rather than a second round trip: at
                // most 100 rows come back, and the mark has to arrive with
                // the row or the bookmark draws itself empty for a moment on
                // a list the user has already saved from.
                Mark = db.UserFoodMarks
                    .Where(m => m.UserId == uid && m.FoodId == x.Id)
                    .Select(m => m.Kind)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        return new FoodPageResponse
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            // Ceiling division, and 0 pages for 0 items rather than 1: an
            // empty result has no page to ask for.
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        };
    }
}

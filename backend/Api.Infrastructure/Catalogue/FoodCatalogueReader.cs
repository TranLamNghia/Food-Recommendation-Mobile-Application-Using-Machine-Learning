using Api.Data;
using Api.Entities;
using Api.Planning;
using Api.Ml;
using Microsoft.EntityFrameworkCore;

namespace Api.Catalogue;

/// <summary>
/// <see cref="IFoodCatalogueReader"/> over EF Core — the catalogue queries
/// of specification §7.5.1 and §7.5.2.
/// </summary>
///
/// <remarks>
/// <para>This is the only class in the slice that knows MySQL exists. The
/// use cases above it ask for a page or a tag list; what arrives is already
/// the shape the answer needs.</para>
///
/// <para><c>AppDbContext</c> is taken directly and is NOT hidden behind a
/// narrower seam. There is nothing to hide it from: everything on this side
/// of <see cref="IFoodCatalogueReader"/> is persistence by definition.</para>
/// </remarks>
public sealed class FoodCatalogueReader(AppDbContext db) : IFoodCatalogueReader
{
    public async Task<FoodPageResponse> PageAsync(
        string uid,
        HashSet<string> safeIds,
        FoodSearchFilters filters,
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

    public async Task<(Foods Food, FoodCategories Category)?> VisibleAsync(
        string id, string uid, CancellationToken ct)
    {
        var row = await db.Foods
            .Where(f => f.Id == id
                        && f.IsActive
                        && (f.OwnerId == null || f.OwnerId == uid))
            .Join(db.FoodCategories, f => f.CategoryId, c => c.Id,
                  (f, c) => new { Food = f, Category = c })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Food, row.Category);
    }

    public async Task<FoodNutrition?> NutritionAsync(
        string id, CancellationToken ct)
        => await db.FoodNutrition.FirstOrDefaultAsync(n => n.FoodId == id, ct);

    /// <summary>
    /// This user's bookmark on this dish, or <c>null</c> when there is none.
    /// </summary>
    public async Task<string?> MarkAsync(
        string uid, string id, CancellationToken ct)
        => await db.UserFoodMarks
            .Where(m => m.UserId == uid && m.FoodId == id)
            .Select(m => m.Kind)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The dish's tags, ordered by type then Vietnamese name so the screen
    /// draws them in a stable order.
    /// </summary>
    public async Task<List<FoodTagDto>> TagsAsync(
        string id, CancellationToken ct)
        => await db.FoodTags
            .Where(ft => ft.FoodId == id)
            .Join(db.Tags, ft => ft.TagId, t => t.Id,
                  (ft, t) => new FoodTagDto
                  {
                      Id = t.Id,
                      NameVi = t.NameVi,
                      TagType = t.TagType,
                  })
            .OrderBy(t => t.TagType)
            .ThenBy(t => t.NameVi)
            .ToListAsync(ct);

    /// <summary>
    /// The health warnings for this dish, out of the ML service's answer.
    ///
    /// <para>Empty when <paramref name="unsafeEntry"/> is <c>null</c> —
    /// which is both "the dish is fine for this user" and, for §7.5.3,
    /// "safety could not be asked". The caller decides which, because only
    /// it knows whether the call failed.</para>
    /// </summary>
    public async Task<List<FoodWarningDto>> WarningsAsync(
        MlFoodSafetyItem? unsafeEntry, CancellationToken ct)
    {
        if (unsafeEntry is null) return [];

        // The condition names come back from the ML service as
        // `conditions.name_vi`; the ids are looked up here so the app can act
        // on a warning — open the declaration screen at the right row.
        var byName = await db.Conditions
            .ToDictionaryAsync(c => c.NameVi, c => new { c.Id, c.Code }, ct);

        return unsafeEntry.Reasons
            // The user's own block is not a warning. It reaches the screen as
            // `mark` instead, so the switch can be drawn on without the page
            // also claiming a health reason that does not exist.
            .Where(r => !r.UserChoice)
            .Select(r => new FoodWarningDto
            {
                ConditionId = byName.TryGetValue(r.Condition, out var c)
                    ? c.Id
                    : null,
                // The code §7.5.2's example shows. Added by migration 008;
                // until then there was no `conditions.code` and the id went
                // out in its place.
                ConditionCode = byName.TryGetValue(r.Condition, out var cc)
                    ? cc.Code
                    : null,
                ConditionName = r.Condition,
                RuleType = r.RuleType,
                Message = FoodWarnings.Message(r),
                IsHard = true,
                MissingData = r.MissingData,
            })
            .ToList();
    }

    /// <summary>
    /// This user's most recent rating of the dish, or <c>null</c>.
    /// </summary>
    public async Task<MyFeedbackDto?> LatestFeedbackAsync(
        string uid, string id, CancellationToken ct)
        => await db.Feedbacks
            .Where(fb => fb.UserId == uid && fb.FoodId == id)
            // The most recent one. `idx_user_food_time` indexes exactly this
            // ordering, and the column has no unique key on purpose: taste
            // changes, and both ratings are kept.
            .OrderByDescending(fb => fb.CreatedAt)
            .ThenByDescending(fb => fb.Id)
            .Select(fb => new MyFeedbackDto
            {
                Id = fb.Id,
                Rating = fb.Rating,
                Comment = fb.Comment,
                CreatedAt = fb.CreatedAt,
            })
            .FirstOrDefaultAsync(ct);
}

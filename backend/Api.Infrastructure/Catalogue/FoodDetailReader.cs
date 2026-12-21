using Api.Data;
using Api.Entities;
using Api.Ml;
using Microsoft.EntityFrameworkCore;

namespace Api.Catalogue;

/// <summary>
/// The four reads and one mapping behind <c>GET /api/v1/foods/{id}</c> —
/// specification §7.5.2.
/// </summary>
///
/// <remarks>
/// <para>Lifted out of <see cref="FoodController"/>, which chose the status
/// codes for this endpoint in the middle of running its queries. The
/// decisions stayed there — a missing dish is still <c>404</c> there, a
/// dish with no nutrition row is still <c>500</c> there, and an unreachable
/// ML service is still reported there. What moved is only what does not
/// decide anything.</para>
///
/// <para>Each method is one read, named for what it returns, so the
/// endpoint now reads as the list of parts a detail screen is made of.</para>
/// </remarks>
public static class FoodDetailReader
{
    /// <summary>
    /// This user's bookmark on this dish, or <c>null</c> when there is none.
    /// </summary>
    public static async Task<string?> MarkAsync(
        AppDbContext db, string uid, string id, CancellationToken ct)
        => await db.UserFoodMarks
            .Where(m => m.UserId == uid && m.FoodId == id)
            .Select(m => m.Kind)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The dish's tags, ordered by type then Vietnamese name so the screen
    /// draws them in a stable order.
    /// </summary>
    public static async Task<List<FoodTagDto>> TagsAsync(
        AppDbContext db, string id, CancellationToken ct)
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
    public static async Task<List<FoodWarningDto>> WarningsAsync(
        AppDbContext db, MlFoodSafetyItem? unsafeEntry, CancellationToken ct)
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
    public static async Task<MyFeedbackDto?> LatestFeedbackAsync(
        AppDbContext db, string uid, string id, CancellationToken ct)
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

    /// <summary>
    /// The nutrition row as §7.5.2 sends it — fifteen columns copied across,
    /// nothing computed.
    /// </summary>
    public static FoodNutritionDto NutritionDto(FoodNutrition n)
        => new()
        {
            ServingSizeG = n.ServingSizeG,
            CaloriesKcal = n.CaloriesKcal,
            ProteinG = n.ProteinG,
            CarbsG = n.CarbsG,
            FatG = n.FatG,
            FiberG = n.FiberG,
            SugarG = n.SugarG,
            SodiumMg = n.SodiumMg,
            CholesterolMg = n.CholesterolMg,
            PurineMg = n.PurineMg,
            CalciumMg = n.CalciumMg,
            IronMg = n.IronMg,
            ZincMg = n.ZincMg,
            VitaminAMcg = n.VitaminAMcg,
            VitaminCMg = n.VitaminCMg,
        };
}

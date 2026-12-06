using Api.Data;
using Api.Http;
using Api.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <summary>
/// Cohort and catalogue figures — specification §7.11.5 and §7.11.6.
///
/// <para><b>Every number is measured, none is a literal.</b> The
/// specification's example blocks quote <c>totalFoods: 318</c> and
/// <c>spiceCoverage {24, 318}</c>; those were the catalogue of the day it
/// was written. Hard-coding any of them would produce a dashboard that
/// stays confidently wrong after the next data load, which is worse than
/// one that is empty.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/stats")]
[Authorize]
[AdminOnly]
public sealed class AdminStatsController(AppDbContext db) : ControllerBase
{
    /// <summary><c>user_preference_profiles.stage</c>'s ENUM, in order.</summary>
    private static readonly string[] Stages = ["cold", "content", "hybrid", "ml"];

    /// <summary>
    /// <c>ml_training_samples.source</c>'s ENUM — all seven, in schema
    /// order. §7.11.5 names these as the keys because an earlier draft
    /// invented two that are not in the ENUM, and a page reading those
    /// shows zeros without any error.
    /// </summary>
    private static readonly string[] Sources =
        ["feedback", "swipe", "diary", "plan_kept", "plan_replaced",
         "plan_skipped", "random_neg"];

    /// <summary><c>foods.dish_role</c>'s ENUM — all seven.</summary>
    private static readonly string[] DishRoles =
        ["main", "side_protein", "side_veg", "soup", "snack", "dessert",
         "drink"];

    /// <summary>
    /// How much of the active catalogue must carry a popularity score
    /// before ranking by it means anything.
    ///
    /// <para>Half is a judgement, and a lenient one. The real failure is
    /// not sparseness as such: it is that the column is non-zero exactly on
    /// the dishes somebody was surveyed about, so a ranking over a sparse
    /// column sorts by "has this dish been asked about" and calls the
    /// result popularity. Below this line the page is told to say so
    /// instead of drawing a table.</para>
    /// </summary>
    private const decimal PopularityUsableShare = 0.50m;

    private ObjectResult Invalid(string field, string message)
        => ApiProblem.Make(
            400, ErrorCode.ValidationFailed, "Dữ liệu gửi lên không hợp lệ",
            HttpContext.TraceIdentifier,
            [new ApiError.FieldError { Field = field, Message = message }]);

    // ── §7.11.5 — people ──────────────────────────────────────────────

    /// <summary><c>GET /admin/stats/users</c>.</summary>
    [HttpGet("users")]
    public async Task<IActionResult> Users(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        CancellationToken ct = default)
    {
        if (from is not null && to is not null && from > to)
        {
            return Invalid("from", "`from` phải trước hoặc bằng `to`");
        }

        var users = db.Users.AsNoTracking();
        if (from is not null)
        {
            var lower = from.Value.ToDateTime(TimeOnly.MinValue);
            users = users.Where(u => u.CreatedAt >= lower);
        }
        if (to is not null)
        {
            // Inclusive of the whole closing day: `to` names a date, and a
            // naive `<= to 00:00` would silently drop everything that
            // happened on it.
            var upper = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
            users = users.Where(u => u.CreatedAt < upper);
        }

        var total = await users.CountAsync(ct);
        var onboarded = await users
            .CountAsync(u => u.OnboardingCompletedAt != null, ct);

        var stageRows = await users
            .Join(db.UserPreferenceProfiles.AsNoTracking(),
                  u => u.Id, p => p.UserId, (u, p) => p.Stage)
            .GroupBy(stage => stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var byStage = Stages.ToDictionary(
            s => s, s => stageRows.FirstOrDefault(r => r.Stage == s)?.Count ?? 0);

        // `ml_training_samples` holds one row per (version, user, food,
        // source), and four dataset versions have been built. Counting
        // across all of them reports a single swipe four times, so the
        // figures are taken from ONE version: the one the serving model was
        // trained on, falling back to the newest built.
        var version = await db.MlModels.AsNoTracking()
            .Where(m => m.IsActive)
            .Select(m => m.DatasetVersion)
            .FirstOrDefaultAsync(ct)
            ?? await db.MlTrainingSamples.AsNoTracking()
                .OrderByDescending(s => s.CreatedAt)
                .Select(s => s.DatasetVersion)
                .FirstOrDefaultAsync(ct);

        var samples = db.MlTrainingSamples.AsNoTracking()
            .Where(s => s.DatasetVersion == version);
        if (from is not null)
        {
            var lower = from.Value.ToDateTime(TimeOnly.MinValue);
            samples = samples.Where(s => s.CollectedAt >= lower);
        }
        if (to is not null)
        {
            var upper = to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
            samples = samples.Where(s => s.CollectedAt < upper);
        }

        var sourceRows = await samples
            .GroupBy(s => s.Source)
            .Select(g => new { Source = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var bySource = Sources.ToDictionary(
            s => s, s => sourceRows.FirstOrDefault(r => r.Source == s)?.Count ?? 0);

        // Grouped in C# rather than SQL: MySQL's `YEARWEEK` and ISO-8601
        // weeks disagree at the turn of the year, and the label the page
        // prints is an ISO one ("2026-W46").
        var collected = await samples
            .Select(s => s.CollectedAt)
            .ToListAsync(ct);
        var byWeek = collected
            .GroupBy(IsoWeek)
            .OrderBy(g => g.Key)
            .Select(g => new AdminUserStatsResponse.WeekCount
            {
                Week = g.Key,
                Count = g.Count(),
            })
            .ToList();

        var conditionRows = await users
            .Join(db.UserConditions.AsNoTracking(),
                  u => u.Id, uc => uc.UserId, (u, uc) => uc.ConditionId)
            .Join(db.Conditions.AsNoTracking(),
                  id => id, c => c.Id, (id, c) => c.NameVi)
            .GroupBy(name => name)
            .Select(g => new AdminUserStatsResponse.ConditionCount
            {
                ConditionName = g.Key,
                Users = g.Count(),
            })
            .OrderByDescending(x => x.Users)
            .ThenBy(x => x.ConditionName)
            .Take(10)
            .ToListAsync(ct);

        return Ok(new AdminUserStatsResponse
        {
            TotalUsers = total,
            ByStage = byStage,
            NoProfile = total - byStage.Values.Sum(),
            OnboardingCompletionPct = total == 0
                ? 0m
                : Math.Round(100m * onboarded / total, 1,
                             MidpointRounding.AwayFromZero),
            SignalsByWeek = byWeek,
            BySignalSource = bySource,
            TopConditions = conditionRows,
            Empty = total == 0,
        });
    }

    // ── §7.11.6 — the catalogue ───────────────────────────────────────

    /// <summary><c>GET /admin/stats/foods</c>.</summary>
    [HttpGet("foods")]
    public async Task<IActionResult> Foods(CancellationToken ct = default)
    {
        var foods = db.Foods.AsNoTracking().Where(f => f.OwnerId == null);

        var total = await foods.CountAsync(ct);
        var active = await foods.CountAsync(f => f.IsActive, ct);
        var spicy = await foods.CountAsync(f => f.SpiceLevel > 0, ct);
        var scored = await foods.CountAsync(f => f.PopularityScore > 0, ct);

        var byCategory = await foods
            .Join(db.FoodCategories.AsNoTracking(),
                  f => f.CategoryId, c => c.Id, (f, c) => c.Name)
            .GroupBy(name => name)
            .Select(g => new AdminFoodStatsResponse.CategoryCount
            {
                CategoryName = g.Key,
                Count = g.Count(),
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.CategoryName)
            .ToListAsync(ct);

        var roleRows = await foods
            .GroupBy(f => f.DishRole)
            .Select(g => new { Role = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var byRole = DishRoles.ToDictionary(
            r => r, r => roleRows.FirstOrDefault(x => x.Role == r)?.Count ?? 0);

        // Counted with a LEFT join so a dish with no `food_nutrition` row is
        // missing every column rather than missing from the figures.
        var nutrition = await
            (from f in foods
             join n in db.FoodNutrition.AsNoTracking()
                 on f.Id equals n.FoodId into nn
             from n in nn.DefaultIfEmpty()
             select new
             {
                 FiberG = n == null ? null : n.FiberG,
                 SugarG = n == null ? null : n.SugarG,
                 SodiumMg = n == null ? null : n.SodiumMg,
                 CholesterolMg = n == null ? null : n.CholesterolMg,
                 PurineMg = n == null ? null : n.PurineMg,
                 CalciumMg = n == null ? null : n.CalciumMg,
                 IronMg = n == null ? null : n.IronMg,
                 ZincMg = n == null ? null : n.ZincMg,
                 VitaminAMcg = n == null ? null : n.VitaminAMcg,
                 VitaminCMg = n == null ? null : n.VitaminCMg,
             })
            .ToListAsync(ct);

        var missing = new Dictionary<string, int>
        {
            ["fiber_g"] = nutrition.Count(x => x.FiberG is null),
            ["sugar_g"] = nutrition.Count(x => x.SugarG is null),
            ["sodium_mg"] = nutrition.Count(x => x.SodiumMg is null),
            ["cholesterol_mg"] = nutrition.Count(x => x.CholesterolMg is null),
            ["purine_mg"] = nutrition.Count(x => x.PurineMg is null),
            ["calcium_mg"] = nutrition.Count(x => x.CalciumMg is null),
            ["iron_mg"] = nutrition.Count(x => x.IronMg is null),
            ["zinc_mg"] = nutrition.Count(x => x.ZincMg is null),
            ["vitamin_a_mcg"] = nutrition.Count(x => x.VitaminAMcg is null),
            ["vitamin_c_mg"] = nutrition.Count(x => x.VitaminCMg is null),
        };

        var usable = active > 0
                     && scored >= PopularityUsableShare * active;

        return Ok(new AdminFoodStatsResponse
        {
            TotalFoods = total,
            ActiveFoods = active,
            ByCategory = byCategory,
            ByDishRole = byRole,
            MissingNutrition = missing,
            SpiceCoverage = new() { NonZero = spicy, Total = total },
            PopularityUsable = usable,
            PopularityCoverage = new() { NonZero = scored, Total = active },
            PopularityNote = usable
                ? null
                : $"Chỉ {scored}/{active} món có điểm phổ biến, nên bảng xếp "
                  + "hạng theo độ phổ biến chưa có hiệu lực: cột này khác 0 "
                  + "đúng ở những món đã được khảo sát, nên nó xếp theo \"món "
                  + "nào từng được hỏi\" chứ không theo độ phổ biến.",
        });
    }

    /// <summary>
    /// The ISO-8601 week label of one instant, as <c>2026-W46</c>.
    ///
    /// <para><c>ISOWeek.GetYear</c> rather than <c>CollectedAt.Year</c>: the
    /// first days of January can belong to the last week of the previous
    /// ISO year, and taking the calendar year there produces a label like
    /// <c>2027-W53</c> that sorts before every week of 2026.</para>
    /// </summary>
    private static string IsoWeek(DateTime at)
        => $"{System.Globalization.ISOWeek.GetYear(at)}-W"
           + $"{System.Globalization.ISOWeek.GetWeekOfYear(at):D2}";
}

using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Api.Http;
using Api.Profile;
using Api.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <summary>
/// Reading and correcting the shared catalogue — specification §7.11.1 and
/// §7.11.2.
///
/// <para><b>Why an administrator needs this at all.</b> The catalogue is
/// loaded from recipe files by <c>tools/load_foods.py</c>, and that is the
/// right way to add dishes in bulk. What it cannot do is fix one wrong
/// figure found in use: a sodium value that excludes every hypertensive
/// user from a dish they could eat, or a missing <c>fiber_g</c> that makes
/// the F1 filter skip a dish silently. Those are single-record corrections,
/// and they need a path that is not "re-run the loader".</para>
///
/// <para><b>Both endpoints carry <c>[AdminOnly]</c> individually.</b> The
/// attribute is on the class, which covers both, and §7.11 asks for the
/// check at the controller layer rather than as a global default — see
/// <see cref="AdminOnlyAttribute"/> for why that is the opposite choice from
/// <c>ActiveAccountFilter</c>.</para>
///
/// <para><b>What this controller deliberately cannot do: delete.</b> Eight
/// tables reference <c>foods</c>, including <c>food_diary</c> and
/// <c>ml_training_samples</c>. A hard delete would remove meals people
/// recorded eating and rows belonging to a frozen
/// <c>dataset_version</c> — the figures Chapter 3 quotes would stop
/// reproducing. Retiring a dish is <c>isActive = false</c>, and that is the
/// whole of it.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/foods")]
[Authorize]
[AdminOnly]
public sealed class AdminFoodController(
    AppDbContext db,
    ILogger<AdminFoodController> log) : ControllerBase
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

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

    private ObjectResult Fail(int status, string code, string message)
        => ApiProblem.Make(status, code, message, HttpContext.TraceIdentifier);

    private ObjectResult Invalid(string field, string message)
        => ApiProblem.Make(
            400, ErrorCode.ValidationFailed, "Dữ liệu gửi lên không hợp lệ",
            HttpContext.TraceIdentifier,
            [new ApiError.FieldError { Field = field, Message = message }]);

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── §7.11.1 — the list ────────────────────────────────────────────

    /// <summary>
    /// <c>GET /admin/foods</c> — the catalogue, filtered for editing.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? categoryId = null,
        [FromQuery] string? dishRole = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] bool? hasMissingNutrition = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        if (page < 1)
        {
            return Invalid("page", "Trang phải từ 1 trở lên");
        }
        if (pageSize is < 1 or > MaxPageSize)
        {
            return Invalid(
                "pageSize", $"Số món mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        if (dishRole is not null && !Enums.DishRole.Contains(dishRole))
        {
            return Invalid("dishRole", "Vai trò món không hợp lệ");
        }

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

        return Ok(new AdminFoodPageResponse
        {
            Items = [.. page_.Select(x => Row(x.Food, x.CategoryName, x.Nutrition))],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        });
    }

    // ── §7.11.9 — adding a dish to the shared catalogue ───────────────

    /// <summary>
    /// <c>POST /admin/foods</c> — a new dish in the shared catalogue.
    /// </summary>
    ///
    /// <remarks>
    /// <para><b>Not the same as <c>POST /foods</c>.</b> That one writes a
    /// dish belonging to the caller (<c>owner_id = &lt;user&gt;</c>): their
    /// own recipe, visible to nobody else, never scored for anybody else.
    /// This one writes <c>owner_id = NULL</c>, which the schema's own
    /// comment defines as a dish the administrators keep — part of the 771
    /// every plan is built from.</para>
    ///
    /// <para>The request body is <see cref="CreateFoodRequest"/>, reused
    /// rather than copied. Two shapes for one concept drift apart, and the
    /// field that drifts is always the one nobody tests.</para>
    ///
    /// <para><b>There is deliberately no delete.</b> Seven tables point at
    /// <c>foods</c> with <c>ON DELETE CASCADE</c> — including
    /// <c>food_diary</c> and <c>meal_plan_items</c> — so removing a dish
    /// would erase it from the eating history of everyone who ever ate it.
    /// Retiring a dish is <c>isActive = false</c> through §7.11.2, which
    /// stops it being suggested and leaves every past plan and diary line
    /// exactly as it was. The schema says the same thing in its own words:
    /// "XÓA MỀM ... KHÔNG dùng DELETE".</para>
    /// </remarks>
    [HttpPost]
    public async Task<IActionResult> Create(
        AdminCreateFoodRequest req, CancellationToken ct = default)
    {
        var name = req.Name!.Trim();
        if (name.Length < 2)
        {
            return Invalid("name", "Tên món dài từ 2 đến 200 ký tự");
        }

        var categoryId = req.CategoryId!.Trim();
        var category = await db.FoodCategories
            .FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Invalid("categoryId", "Nhóm món không tồn tại");
        }

        // Any tag, not just allergen and diet. `POST /foods` limits a
        // user's own dish to those two because the others -- cooking
        // method, texture, the rest -- describe the catalogue's own
        // vocabulary, which is this screen's to curate.
        var tagIds = (req.TagIds ?? []).Distinct().ToList();
        if (tagIds.Count > 0)
        {
            var known = await db.Tags
                .Where(tag => tagIds.Contains(tag.Id))
                .Select(tag => tag.Id)
                .ToListAsync(ct);
            var unknown = tagIds.Except(known).ToList();
            if (unknown.Count > 0)
            {
                return Invalid(
                    "tagIds",
                    $"Nhãn không tồn tại: {string.Join(", ", unknown)}");
            }
        }

        // `uq_food_name` is on `(COALESCE(owner_id, ''), name)`, so a
        // shared dish collides with other SHARED dishes only -- a user may
        // keep a private "Phở bò" of their own. Checked in the database
        // rather than in C#, because the key compares under the column's
        // collation and a C# comparison would disagree about case and
        // accents.
        if (await db.Foods.AnyAsync(
                f => f.OwnerId == null && f.Name == name, ct))
        {
            return Fail(409, ErrorCode.FoodAlreadyExists,
                        "Danh mục chung đã có món trùng tên");
        }

        var n = req.Nutrition!;
        var now = Clock.Now;
        var food = new Foods
        {
            Id = Guid.NewGuid().ToString(),
            CategoryId = categoryId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(req.Description)
                ? null
                : req.Description.Trim(),
            ImageUrl = Trimmed(req.ImageUrl),
            SpiceLevel = (byte)(req.SpiceLevel ?? 0),
            DishRole = req.DishRole!,
            PopularityScore = 0m,
            IsActive = true,
            // THE line that makes this a catalogue dish.
            OwnerId = null,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // Two saves inside one transaction, the dish first: the entities
        // carry no navigation between them, so EF does not know
        // `food_nutrition` depends on `foods` and may try to insert it
        // first, which the foreign key refuses.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Foods.Add(food);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two requests with the same name, both past the check above.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (await db.Foods.AnyAsync(
                    f => f.OwnerId == null && f.Name == name, ct))
            {
                return Fail(409, ErrorCode.FoodAlreadyExists,
                            "Danh mục chung đã có món trùng tên");
            }
            throw;
        }

        db.FoodNutrition.Add(new FoodNutrition
        {
            Id = Guid.NewGuid().ToString(),
            FoodId = food.Id,
            ServingSizeG = (ushort)req.ServingSizeG!.Value,
            CaloriesKcal = Round2(n.Calories!.Value),
            // The three macros are `NOT NULL DEFAULT 0`; everything else
            // stays NULL when it was not given, because a 0 typed for "I
            // do not know" is believed by the safety filter.
            ProteinG = Round2(n.ProteinG ?? 0m),
            CarbsG = Round2(n.CarbsG ?? 0m),
            FatG = Round2(n.FatG ?? 0m),
            FiberG = Round2(n.FiberG),
            SugarG = Round2(n.SugarG),
            SodiumMg = Round2(n.SodiumMg),
            PurineMg = Round2(n.PurineMg),
            UpdatedAt = now,
        });
        foreach (var tag in tagIds)
        {
            db.FoodTags.Add(new FoodTags { FoodId = food.Id, TagId = tag });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        log.LogInformation(
            "Admin {Admin} added {Food} to the shared catalogue",
            UserId, food.Id);

        var nutrition = await db.FoodNutrition
            .FirstAsync(x => x.FoodId == food.Id, ct);
        return StatusCode(
            StatusCodes.Status201Created,
            Row(food, category.Name, nutrition));
    }

    private static string? Trimmed(string? v)
        => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static decimal Round2(decimal v)
        => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static decimal? Round2(decimal? v)
        => v is { } x ? Round2(x) : null;

    // ── §7.11.2 — the edit ────────────────────────────────────────────

    /// <summary>
    /// <c>PUT /admin/foods/{id}</c> — correct one dish.
    /// </summary>
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(
        string id,
        AdminFoodUpdateRequest req,
        CancellationToken ct = default)
    {
        var food = await db.Foods.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (food is null)
        {
            return Fail(404, ErrorCode.NotFound, "Không tìm thấy món này");
        }

        var category = await db.FoodCategories
            .FirstOrDefaultAsync(c => c.Id == req.CategoryId, ct);
        if (category is null)
        {
            return Invalid("categoryId", "Nhóm món không tồn tại");
        }

        var tagIds = (req.TagIds ?? []).Distinct().ToList();
        if (tagIds.Count > 0)
        {
            var known = await db.Tags
                .Where(t => tagIds.Contains(t.Id))
                .Select(t => t.Id)
                .ToListAsync(ct);
            var unknown = tagIds.Except(known).ToList();
            if (unknown.Count > 0)
            {
                return Invalid(
                    "tagIds",
                    $"Nhãn không tồn tại: {string.Join(", ", unknown)}");
            }
        }

        var nutrition = await db.FoodNutrition
            .FirstOrDefaultAsync(n => n.FoodId == id, ct);

        // Work out staleness BEFORE writing anything, while the old values
        // are still readable. Doing it afterwards would need a copy of every
        // column, and a copy taken at the wrong moment is a flag that lies.
        var changed = VectorInputsChanged(food, nutrition, req);

        var now = Clock.Now;
        food.Name = req.Name!.Trim();
        food.CategoryId = req.CategoryId!;
        food.DishRole = req.DishRole!;
        food.SpiceLevel = (byte)(req.SpiceLevel ?? 0);
        food.Description = string.IsNullOrWhiteSpace(req.Description)
            ? null
            : req.Description.Trim();
        // Blank clears the photo, which is the only way to take one off a
        // dish: §7.11.2 replaces the whole record, so a field left out of
        // the body is a field being set to nothing.
        food.ImageUrl = Trimmed(req.ImageUrl);
        food.IsActive = req.IsActive!.Value;
        food.UpdatedAt = now;

        var n = req.Nutrition!;
        if (nutrition is null)
        {
            nutrition = new FoodNutrition
            {
                Id = Guid.NewGuid().ToString(),
                FoodId = food.Id,
            };
            db.FoodNutrition.Add(nutrition);
        }
        nutrition.ServingSizeG = (ushort)req.ServingSizeG!.Value;
        nutrition.CaloriesKcal = n.Calories!.Value;
        // A macro left out is 0, not NULL: those three columns are NOT NULL
        // in the schema. Every other figure left out stays NULL, because a 0
        // typed for "I don't know" would be believed by the safety filter —
        // §7.5.3's second note, and it matters more here, since this is the
        // screen where a figure gets corrected.
        nutrition.ProteinG = n.ProteinG ?? 0;
        nutrition.CarbsG = n.CarbsG ?? 0;
        nutrition.FatG = n.FatG ?? 0;
        nutrition.FiberG = n.FiberG;
        nutrition.SugarG = n.SugarG;
        nutrition.SodiumMg = n.SodiumMg;
        nutrition.PurineMg = n.PurineMg;
        nutrition.UpdatedAt = now;

        // Replace the tag set wholesale, per §7.11.2. Removing the old rows
        // is what makes a wrong allergen tag fixable at all.
        var existing = await db.FoodTags.Where(ft => ft.FoodId == id)
                                        .ToListAsync(ct);
        db.FoodTags.RemoveRange(existing);
        foreach (var tag in tagIds)
        {
            db.FoodTags.Add(new FoodTags { FoodId = id, TagId = tag });
        }

        await db.SaveChangesAsync(ct);

        if (changed.Count > 0)
        {
            // Logged at warning level, not information: something has to
            // rebuild the vector before the next plan is generated, and if
            // nothing does, the only trace that scores went wrong is this
            // line.
            log.LogWarning(
                "Admin {Admin} edited food {Food}; feature vector is stale "
                + "({Columns})",
                UserId, id, string.Join(", ", changed));
        }

        return Ok(new AdminFoodUpdateResponse
        {
            Food = Row(food, category.Name, nutrition),
            FeatureVectorStale = changed.Count > 0,
            ChangedVectorInputs = changed,
        });
    }

    // ── Shared ────────────────────────────────────────────────────────

    private static AdminFoodListItemDto Row(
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
    private static List<string> Missing(FoodNutrition? n)
        => n is null
            ? [.. NullableNutrients.Select(x => x.Column)]
            : [.. NullableNutrients.Where(x => x.Read(n) is null)
                                   .Select(x => x.Column)];

    /// <summary>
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
    private static List<string> VectorInputsChanged(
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

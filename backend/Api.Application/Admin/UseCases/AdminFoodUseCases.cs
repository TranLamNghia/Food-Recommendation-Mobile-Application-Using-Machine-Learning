using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Nutrition;
using Api.Profile;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Admin;

/// <summary>The catalogue, filtered for editing — specification §7.11.1.</summary>
public sealed class ListCatalogue(IAdminFoodRepository foods)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<UseCaseResult<AdminFoodPageResponse>> HandleAsync(
        string? q, string? categoryId, string? dishRole, bool? isActive,
        bool? hasMissingNutrition, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1)
        {
            return UseCaseError.Invalid("page", "Trang phải từ 1 trở lên");
        }
        if (pageSize is < 1 or > MaxPageSize)
        {
            return UseCaseError.Invalid(
                "pageSize", $"Số món mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        if (dishRole is not null && !Enums.DishRole.Contains(dishRole))
        {
            return UseCaseError.Invalid("dishRole", "Vai trò món không hợp lệ");
        }
        return await foods.PageAsync(
            string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
            categoryId, dishRole, isActive, hasMissingNutrition,
            page, pageSize, ct);
    }
}

/// <summary>
/// Add a dish to the shared catalogue — specification §7.11.9.
///
/// <para><b>Not the same as <c>POST /foods</c>.</b> That one writes a dish
/// belonging to the caller; this one writes <c>owner_id = NULL</c>, which
/// the schema defines as a dish the administrators keep.</para>
/// </summary>
public sealed class AddCatalogueFood(
    IAdminFoodRepository foods,
    IUnitOfWork uow,
    ILogger<AddCatalogueFood> log)
{
    public async Task<UseCaseResult<AdminFoodListItemDto>> HandleAsync(
        string callerId, AdminCreateFoodRequest req, CancellationToken ct)
    {
        var name = req.Name!.Trim();
        if (name.Length < 2)
        {
            return UseCaseError.Invalid(
                "name", "Tên món dài từ 2 đến 200 ký tự");
        }

        var categoryId = req.CategoryId!.Trim();
        var category = await foods.FindCategoryAsync(categoryId, ct);
        if (category is null)
        {
            return UseCaseError.Invalid("categoryId", "Nhóm món không tồn tại");
        }

        // Any tag, not just allergen and diet. §7.5.3 limits a user's own
        // dish to those two because the others — cooking method, texture,
        // the rest — describe the catalogue's own vocabulary, which is this
        // screen's to curate.
        var tagIds = (req.TagIds ?? []).Distinct().ToList();
        if (tagIds.Count > 0)
        {
            var unknown = tagIds
                .Except(await foods.KnownTagIdsAsync(tagIds, ct))
                .ToList();
            if (unknown.Count > 0)
            {
                return UseCaseError.Invalid(
                    "tagIds", $"Nhãn không tồn tại: {string.Join(", ", unknown)}");
            }
        }

        if (await foods.SharedNameTakenAsync(name, ct))
        {
            return Taken();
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
            ImageUrl = AdminFoodRules.Trimmed(req.ImageUrl),
            SpiceLevel = (byte)(req.SpiceLevel ?? 0),
            DishRole = req.DishRole!,
            PopularityScore = 0m,
            IsActive = true,
            // THE line that makes this a catalogue dish.
            OwnerId = null,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // TWO SAVES INSIDE ONE TRANSACTION, THE DISH FIRST: the entities
        // carry no navigation between them, so EF does not know
        // `food_nutrition` depends on `foods` and may try to insert it
        // first, which the foreign key refuses.
        await using var tx = await uow.BeginTransactionAsync(ct);
        foods.Add(food);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (WriteConflictException)
        {
            // Two requests with the same name, both past the check above.
            await tx.RollbackAsync(ct);
            uow.DiscardPendingChanges();
            if (await foods.SharedNameTakenAsync(name, ct))
            {
                return Taken();
            }
            throw;
        }

        var nutrition = new FoodNutrition
        {
            Id = Guid.NewGuid().ToString(),
            FoodId = food.Id,
            ServingSizeG = (ushort)req.ServingSizeG!.Value,
            CaloriesKcal = Figures.Round2(n.Calories!.Value),
            // The three macros are `NOT NULL DEFAULT 0`; everything else
            // stays NULL when it was not given, because a 0 typed for "I do
            // not know" is believed by the safety filter.
            ProteinG = Figures.Round2(n.ProteinG ?? 0m),
            CarbsG = Figures.Round2(n.CarbsG ?? 0m),
            FatG = Figures.Round2(n.FatG ?? 0m),
            FiberG = Figures.Round2(n.FiberG),
            SugarG = Figures.Round2(n.SugarG),
            SodiumMg = Figures.Round2(n.SodiumMg),
            PurineMg = Figures.Round2(n.PurineMg),
            UpdatedAt = now,
        };
        foods.Add(nutrition);
        foreach (var tag in tagIds)
        {
            foods.Add(new FoodTags { FoodId = food.Id, TagId = tag });
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        log.LogInformation(
            "Admin {Admin} added {Food} to the shared catalogue",
            callerId, food.Id);

        return AdminFoodRow.Row(food, category.Name, nutrition);
    }

    internal static UseCaseError Taken()
        => new(409, ErrorCode.FoodAlreadyExists,
               "Danh mục chung đã có món trùng tên");
}

/// <summary>Correct one dish — specification §7.11.2.</summary>
public sealed class EditCatalogueFood(
    IAdminFoodRepository foods,
    IUnitOfWork uow,
    ILogger<EditCatalogueFood> log)
{
    public async Task<UseCaseResult<AdminFoodUpdateResponse>> HandleAsync(
        string callerId, string id, AdminFoodUpdateRequest req,
        CancellationToken ct)
    {
        var food = await foods.FindAsync(id, ct);
        if (food is null)
        {
            return UseCaseError.NotFound("Không tìm thấy món này");
        }
        if (food.OwnerId is not null)
        {
            return UseCaseError.Forbidden(
                "Đây là món riêng của một người dùng, không thuộc danh mục "
                + "chung");
        }

        var name = req.Name!.Trim();
        if (name.Length < 2)
        {
            return UseCaseError.Invalid(
                "name", "Tên món dài từ 2 đến 200 ký tự");
        }

        var category = await foods.FindCategoryAsync(req.CategoryId!, ct);
        if (category is null)
        {
            return UseCaseError.Invalid("categoryId", "Nhóm món không tồn tại");
        }

        var tagIds = (req.TagIds ?? []).Distinct().ToList();
        if (tagIds.Count > 0)
        {
            var unknown = tagIds
                .Except(await foods.KnownTagIdsAsync(tagIds, ct))
                .ToList();
            if (unknown.Count > 0)
            {
                return UseCaseError.Invalid(
                    "tagIds", $"Nhãn không tồn tại: {string.Join(", ", unknown)}");
            }
        }

        if (await foods.SharedNameTakenAsync(name, ct, exceptId: id))
        {
            return AddCatalogueFood.Taken();
        }

        var nutrition = await foods.NutritionAsync(id, ct);

        // Work out staleness BEFORE writing anything, while the old values
        // are still readable. Doing it afterwards would need a copy of every
        // column, and a copy taken at the wrong moment is a flag that lies.
        var changed = AdminFoodRules.VectorInputsChanged(food, nutrition, req);

        var now = Clock.Now;
        food.Name = name;
        food.CategoryId = req.CategoryId!;
        food.DishRole = req.DishRole!;
        food.SpiceLevel = (byte)(req.SpiceLevel ?? 0);
        food.Description = string.IsNullOrWhiteSpace(req.Description)
            ? null
            : req.Description.Trim();
        food.ImageUrl = AdminFoodRules.Trimmed(req.ImageUrl);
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
            foods.Add(nutrition);
        }
        nutrition.ServingSizeG = (ushort)req.ServingSizeG!.Value;
        nutrition.CaloriesKcal = n.Calories!.Value;
        // A macro left out is 0, not NULL: those three columns are NOT NULL
        // in the schema. Every other figure left out stays NULL, because a 0
        // typed for "I don't know" would be believed by the safety filter —
        // and it matters more here, since this is the screen where a figure
        // gets corrected.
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
        foods.RemoveTags(await foods.TagsOfAsync(id, ct));
        foreach (var tag in tagIds)
        {
            foods.Add(new FoodTags { FoodId = id, TagId = tag });
        }

        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (WriteConflictException)
        {
            // Two renames to the same name, both past the check above.
            uow.DiscardPendingChanges();
            if (await foods.SharedNameTakenAsync(name, ct, exceptId: id))
            {
                return AddCatalogueFood.Taken();
            }
            throw;
        }

        if (changed.Count > 0)
        {
            // Logged at warning level, not information: something has to
            // rebuild the vector before the next plan is generated, and if
            // nothing does, the only trace that scores went wrong is this
            // line.
            log.LogWarning(
                "Admin {Admin} edited food {Food}; feature vector is stale "
                + "({Columns})",
                callerId, id, string.Join(", ", changed));
        }

        return new AdminFoodUpdateResponse
        {
            Food = AdminFoodRow.Row(food, category.Name, nutrition),
            FeatureVectorStale = changed.Count > 0,
            ChangedVectorInputs = changed,
        };
    }
}

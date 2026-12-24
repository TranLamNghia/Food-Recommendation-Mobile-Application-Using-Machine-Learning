using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Nutrition;
using Api.Time;

namespace Api.Catalogue;

/// <summary>
/// Adds a dish only its creator sees — specification §7.5.3.
/// </summary>
///
/// <remarks>
/// <para><b><c>owner_id</c> is always the caller.</b> <c>NULL</c> is the
/// shared catalogue, which only an administrator fills; letting a user write
/// it would let them publish to everyone.</para>
///
/// <para><b>A nutrient not given stays <c>NULL</c>.</b> The F1 filter then
/// excludes the dish wherever one of this user's conditions needs that
/// figure, and flags it <c>missingData</c> — it can still be logged as
/// eaten, it just is never suggested on a guess.</para>
/// </remarks>
public sealed class CreateOwnFood(
    IFoodRepository foods,
    IUnitOfWork uow,
    GetFoodDetail detail)
{
    public async Task<UseCaseResult<FoodDetailResponse>> HandleAsync(
        string uid, CreateFoodRequest req, CancellationToken ct)
    {
        var name = req.Name!.Trim();
        if (name.Length < 2)
        {
            return UseCaseError.Invalid(
                "name", "Tên món dài từ 2 đến 200 ký tự");
        }

        var categoryId = req.CategoryId!.Trim();
        if (!await foods.CategoryExistsAsync(categoryId, ct))
        {
            return UseCaseError.Invalid("categoryId", "Nhóm món không tồn tại");
        }

        var tagIds = (req.TagIds ?? []).Distinct().ToList();
        if (tagIds.Count > 0)
        {
            var usable = await foods.UsableTagIdsAsync(tagIds, ct);
            var refused = tagIds.Except(usable).ToList();
            if (refused.Count > 0)
            {
                return UseCaseError.Invalid(
                    "tagIds",
                    "Nhãn không tồn tại hoặc không phải nhãn dị ứng / chế độ "
                    + "ăn: " + string.Join(", ", refused));
            }
        }

        if (await foods.OwnedNameTakenAsync(uid, name, ct))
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
            SpiceLevel = (byte)(req.SpiceLevel ?? 0),
            DishRole = req.DishRole!,
            PopularityScore = 0m,
            IsActive = true,
            OwnerId = uid,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // TWO SAVES IN ONE TRANSACTION, THE DISH FIRST — and the order is
        // the reason this use case holds the transaction rather than the
        // repository. The entities carry no navigation between them, so EF
        // does not know `food_nutrition` depends on `foods` and may insert
        // it first, which the foreign key refuses.
        await using var tx = await uow.BeginTransactionAsync(ct);
        foods.Add(food);
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (WriteConflictException)
        {
            // Two requests with the same name, both past the check above;
            // `uq_owner_name` let one in. Anything else is rethrown.
            await tx.RollbackAsync(ct);
            uow.DiscardPendingChanges();
            if (await foods.OwnedNameTakenAsync(uid, name, ct))
            {
                return Taken();
            }
            throw;
        }

        foods.Add(new FoodNutrition
        {
            Id = Guid.NewGuid().ToString(),
            FoodId = food.Id,
            ServingSizeG = (ushort)req.ServingSizeG!.Value,
            CaloriesKcal = Figures.Round2(n.Calories!.Value),
            ProteinG = Figures.Round2(n.ProteinG ?? 0m),
            CarbsG = Figures.Round2(n.CarbsG ?? 0m),
            FatG = Figures.Round2(n.FatG ?? 0m),
            FiberG = Figures.Round2(n.FiberG),
            SugarG = Figures.Round2(n.SugarG),
            SodiumMg = Figures.Round2(n.SodiumMg),
            PurineMg = Figures.Round2(n.PurineMg),
            UpdatedAt = now,
        });
        foreach (var tag in tagIds)
        {
            foods.Add(new FoodTags { FoodId = food.Id, TagId = tag });
        }
        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await detail.HandleAsync(
            food.Id, uid, safetyRequired: false, ct);
    }

    private static UseCaseError Taken()
        => new(409, ErrorCode.FoodAlreadyExists,
               "Bạn đã có một món riêng trùng tên");
}

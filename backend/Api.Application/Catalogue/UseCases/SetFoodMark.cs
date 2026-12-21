using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Api.Planning;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Catalogue;

/// <summary>
/// Bookmark a dish, or ask for it not to be suggested — specification
/// §7.5.4.
/// </summary>
public sealed class SetFoodMark(
    IFoodRepository foods,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<SetFoodMark> log)
{
    public async Task<UseCaseResult<FoodMarkResponse>> HandleAsync(
        string uid, string id, string? kind, CancellationToken ct)
    {
        if (await foods.VisibleBriefAsync(id, uid, ct) is not { } food)
        {
            return UseCaseError.NotFound("Không tìm thấy món ăn");
        }

        if (kind == "blocked"
            && await WouldEmptyAMealAsync(uid, food.Id, food.DishRole, ct)
                is { } refusal)
        {
            return refusal;
        }

        var existing = await foods.FindMarkAsync(uid, id, ct);

        if (kind is null)
        {
            if (existing is not null)
            {
                foods.Remove(existing);
                await uow.SaveChangesAsync(ct);
            }
            return new FoodMarkResponse { FoodId = id, Kind = null };
        }

        if (existing is null)
        {
            existing = new UserFoodMarks
            {
                UserId = uid,
                FoodId = id,
                Kind = kind,
                CreatedAt = Clock.Now,
            };
            foods.Add(existing);
            await uow.SaveChangesAsync(ct);
        }
        else if (existing.Kind != kind)
        {
            existing.Kind = kind;
            // The timestamp moves with the kind. It records when the mark now
            // showing was made, and a block carrying the date the user
            // bookmarked the dish would be a false record of a decision they
            // reversed.
            existing.CreatedAt = Clock.Now;
            await uow.SaveChangesAsync(ct);
        }

        return new FoodMarkResponse
        {
            FoodId = id,
            Kind = existing.Kind,
            MarkedAt = existing.CreatedAt,
        };
    }

    /// <summary>
    /// Whether blocking this dish would leave a meal unable to be assembled
    /// — and the refusal to send back if so.
    ///
    /// <para>Blocking a dish can only empty <b>its own</b> role, so the
    /// question is narrow: is this the last dish left in a role that some
    /// meal requires?</para>
    /// </summary>
    private async Task<UseCaseError?> WouldEmptyAMealAsync(
        string uid, string foodId, string dishRole, CancellationToken ct)
    {
        var meals = MealStructure.MealsRequiring(dishRole);
        if (meals.Length == 0)
        {
            // `soup`, `dessert` and `drink`: no meal is assembled around
            // them, so none can be emptied by losing one.
            return null;
        }

        var safety = await ml.FoodSafetyAsync(
            new MlFoodSafetyRequest { UserId = uid }, ct);
        if (safety.Failure is { } failure)
        {
            log.Log(
                failure.IsSystemFault() ? LogLevel.Error : LogLevel.Information,
                "Food catalogue: {Detail}", failure.Detail);
            return failure.ToUseCaseError();
        }

        var pool = safety.Required.SafeFoodIds.ToHashSet();
        if (!pool.Contains(foodId))
        {
            return null;
        }

        var inRole = await foods.OtherIdsInRoleAsync(uid, dishRole, foodId, ct);
        if (inRole.Any(pool.Contains))
        {
            return null;
        }

        return new UseCaseError(
            409, ErrorCode.BlockWouldEmptyMeal,
            $"Đây là món cuối cùng còn lại cho {MealLabels.Join(meals)}. "
            + "Bỏ gợi ý món này thì không dựng được thực đơn. Hãy khai báo "
            + "lại tình trạng sức khỏe, hoặc bỏ chặn một món khác cùng loại.");
    }
}

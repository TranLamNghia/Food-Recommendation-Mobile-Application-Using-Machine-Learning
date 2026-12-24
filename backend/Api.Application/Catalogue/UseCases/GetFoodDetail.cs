using Api.Abstractions;
using Api.Ml;
using Microsoft.Extensions.Logging;

namespace Api.Catalogue;

/// <summary>
/// One food in full — specification §7.5.2.
/// </summary>
public sealed class GetFoodDetail(
    IMlClient ml,
    IFoodCatalogueReader reader,
    ILogger<GetFoodDetail> log)
{
    /// <param name="safetyRequired">
    /// <c>false</c> only for §7.5.3, which has already written the dish when
    /// it gets here: answering <c>503</c> then would send the app to retry a
    /// create that succeeded, and the retry would be a
    /// <c>409 FOOD_ALREADY_EXISTS</c>. So the dish comes back with
    /// <c>isSafeForUser: false</c> and no warnings — the cautious reading —
    /// and the detail screen asks again when it opens.
    /// </param>
    public async Task<UseCaseResult<FoodDetailResponse>> HandleAsync(
        string id, string uid, bool safetyRequired, CancellationToken ct)
    {
        if (await reader.VisibleAsync(id, uid, ct) is not { } row)
        {
            return UseCaseError.NotFound("Không tìm thấy món ăn");
        }

        var nutrition = await reader.NutritionAsync(id, ct);
        if (nutrition is null)
        {
            // The food exists but has no nutrition row, so there is nothing
            // to show and nothing to judge it by. A 404 would be wrong — the
            // dish is there — and inventing zeros would make it look like
            // the safest food in the catalogue.
            log.LogError(
                "Food {Food} has no food_nutrition row, so its detail cannot "
                + "be built.", id);
            return new UseCaseError(
                500, Http.ErrorCode.InternalError,
                "Lỗi máy chủ, vui lòng thử lại");
        }

        var safety = await ml.FoodSafetyAsync(
            new MlFoodSafetyRequest { UserId = uid, FoodIds = [id] }, ct);
        MlFoodSafetyItem? unsafeEntry = null;
        var isSafe = false;
        if (safety.Failure is { } failure)
        {
            if (safetyRequired)
            {
                log.Log(
                    failure.IsSystemFault()
                        ? LogLevel.Error
                        : LogLevel.Information,
                    "Food catalogue: {Detail}", failure.Detail);
                return failure.ToUseCaseError();
            }
            log.LogWarning(
                "Food {Food} was created, but its safety is unknown: {Detail}",
                id, failure.Detail);
        }
        else
        {
            var answer = safety.Required;
            unsafeEntry = answer.Unsafe.FirstOrDefault(u => u.FoodId == id);
            isSafe = FoodSafety.EdibleIds(answer).Contains(id);
        }

        return new FoodDetailResponse
        {
            Id = row.Food.Id,
            OwnerId = row.Food.OwnerId,
            Name = row.Food.Name,
            Description = row.Food.Description,
            ImageUrl = row.Food.ImageUrl,
            Category = new FoodCategoryRefDto
            {
                Id = row.Category.Id,
                Name = row.Category.Name,
            },
            SpiceLevel = row.Food.SpiceLevel,
            DishRole = row.Food.DishRole,
            Nutrition = FoodNutritionMapper.ToDto(nutrition),
            Tags = await reader.TagsAsync(id, ct),
            IsSafeForUser = isSafe,
            Mark = await reader.MarkAsync(uid, id, ct),
            Warnings = await reader.WarningsAsync(unsafeEntry, ct),
            MyFeedback = await reader.LatestFeedbackAsync(uid, id, ct),
        };
    }
}

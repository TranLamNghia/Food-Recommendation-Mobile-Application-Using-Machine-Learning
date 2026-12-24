using Api.Abstractions;
using Api.Ml;
using Api.Profile;
using Microsoft.Extensions.Logging;

namespace Api.Catalogue;

/// <summary>
/// Browse and search the catalogue — specification §7.5.1.
/// </summary>
///
/// <remarks>
/// <para><b>When the ML service is unreachable, this does not answer.</b> A
/// browse list that cannot say which dish is unsafe is worse than no list:
/// with <c>excludeUnsafe=true</c> it would be a list claiming to be filtered
/// when it is not, and with <c>false</c> every <c>isSafeForUser</c> would be
/// a guess.</para>
/// </remarks>
public sealed class SearchFoods(
    IMlClient ml,
    IFoodCatalogueReader reader,
    ILogger<SearchFoods> log)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<UseCaseResult<FoodPageResponse>> HandleAsync(
        string uid, FoodSearchFilters f, CancellationToken ct)
    {
        if (f.Page < 1)
        {
            return UseCaseError.Invalid("page", "Trang phải từ 1 trở lên");
        }
        if (f.PageSize is < 1 or > MaxPageSize)
        {
            return UseCaseError.Invalid(
                "pageSize", $"Số món mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        if (f.MealType is not null && !Enums.MealType.Contains(f.MealType))
        {
            return UseCaseError.Invalid(
                "mealType",
                "Bữa không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.MealType));
        }
        if (f.DishRole is not null && !Enums.DishRole.Contains(f.DishRole))
        {
            return UseCaseError.Invalid(
                "dishRole",
                "Vai trò món không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.DishRole));
        }
        if (f.MaxCalories is <= 0)
        {
            return UseCaseError.Invalid(
                "maxCalories", "Trần năng lượng phải lớn hơn 0");
        }
        if (f.Mark is not null && !Enums.MarkKind.Contains(f.Mark))
        {
            return UseCaseError.Invalid(
                "mark",
                "Dấu món không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.MarkKind));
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

        return await reader.PageAsync(
            uid, FoodSafety.EdibleIds(safety.Required), f, ct);
    }
}

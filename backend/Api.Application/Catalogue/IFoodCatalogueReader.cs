using Api.Entities;
using Api.Ml;

namespace Api.Catalogue;

/// <summary>
/// Everything §7.5.1 lets a caller narrow the catalogue by, already
/// validated by the time a use case passes it on.
/// </summary>
public sealed record FoodSearchFilters(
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
/// The catalogue's read side — specification §7.5.1 and §7.5.2.
/// </summary>
///
/// <remarks>
/// <para><b>It returns DTOs, not entities, and that is the point.</b> A
/// repository that handed back rows for the use case to shape would turn
/// §7.5.1 into one query per food on the page: that query pages BEFORE it
/// projects, and its projection carries a correlated subquery for the user's
/// bookmark — both of them evaluated by MySQL. Asking the read side for the
/// finished page keeps the work where the database can do it, and the use
/// case still never learns that MySQL is involved.</para>
///
/// <para>The write side is <see cref="IFoodRepository"/>. They are separate
/// because they want opposite things: reads want the exact shape the screen
/// needs, writes want tracked entities.</para>
/// </remarks>
public interface IFoodCatalogueReader
{
    /// <summary>One page of the catalogue this user can see.</summary>
    /// <param name="safeIds">
    /// The foods this user may <b>eat</b> — not simply the ML service's
    /// <c>safeFoodIds</c>, because a dish the user merely asked not to be
    /// suggested is still safe to eat.
    /// </param>
    Task<FoodPageResponse> PageAsync(
        string uid, HashSet<string> safeIds, FoodSearchFilters filters,
        CancellationToken ct);

    /// <summary>The dish and its category, or <c>null</c> if this user cannot see it.</summary>
    Task<(Foods Food, FoodCategories Category)?> VisibleAsync(
        string id, string uid, CancellationToken ct);

    /// <summary>The dish's nutrition row, or <c>null</c> when it has none.</summary>
    Task<FoodNutrition?> NutritionAsync(string id, CancellationToken ct);

    /// <summary>This user's bookmark on this dish, or <c>null</c>.</summary>
    Task<string?> MarkAsync(string uid, string id, CancellationToken ct);

    /// <summary>The dish's tags, ordered by type then Vietnamese name.</summary>
    Task<List<FoodTagDto>> TagsAsync(string id, CancellationToken ct);

    /// <summary>
    /// The health warnings for this dish, out of the ML service's answer.
    /// Empty when <paramref name="unsafeEntry"/> is <c>null</c>.
    /// </summary>
    Task<List<FoodWarningDto>> WarningsAsync(
        MlFoodSafetyItem? unsafeEntry, CancellationToken ct);

    /// <summary>This user's most recent rating of the dish, or <c>null</c>.</summary>
    Task<MyFeedbackDto?> LatestFeedbackAsync(
        string uid, string id, CancellationToken ct);
}

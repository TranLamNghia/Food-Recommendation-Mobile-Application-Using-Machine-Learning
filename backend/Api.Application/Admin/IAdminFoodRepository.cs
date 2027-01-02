using Api.Entities;

namespace Api.Admin;

/// <summary>The shared catalogue's write side — §7.11.1, §7.11.9, §7.11.2.</summary>
public interface IAdminFoodRepository
{
    /// <summary>One page of the catalogue, filtered for editing.</summary>
    Task<AdminFoodPageResponse> PageAsync(
        string? q, string? categoryId, string? dishRole, bool? isActive,
        bool? hasMissingNutrition, int page, int pageSize, CancellationToken ct);

    Task<FoodCategories?> FindCategoryAsync(
        string categoryId, CancellationToken ct);

    /// <summary>Which of these tag ids exist. ANY tag type, unlike §7.5.3.</summary>
    Task<List<uint>> KnownTagIdsAsync(
        IReadOnlyCollection<uint> tagIds, CancellationToken ct);

    /// <summary>
    /// Is there already a SHARED dish by this name?
    ///
    /// <para><c>uq_food_name</c> is on <c>(COALESCE(owner_id, ''), name)</c>,
    /// so a shared dish collides with other shared dishes only — a user may
    /// keep a private one of the same name. Asked of the database because
    /// the key compares under the column's collation.</para>
    /// </summary>
    /// <param name="exceptId">The dish being renamed, which is allowed to
    /// keep its own name.</param>
    Task<bool> SharedNameTakenAsync(
        string name, CancellationToken ct, string? exceptId = null);

    Task<Foods?> FindAsync(string id, CancellationToken ct);
    Task<FoodNutrition?> NutritionAsync(string foodId, CancellationToken ct);

    /// <summary>The dish's current tag rows, tracked, for replacing them.</summary>
    Task<List<FoodTags>> TagsOfAsync(string foodId, CancellationToken ct);

    void Add(Foods food);
    void Add(FoodNutrition nutrition);
    void Add(FoodTags tag);
    void RemoveTags(IEnumerable<FoodTags> tags);
}

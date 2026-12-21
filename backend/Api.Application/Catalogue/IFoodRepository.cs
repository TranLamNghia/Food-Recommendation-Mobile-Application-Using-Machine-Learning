using Api.Entities;

namespace Api.Catalogue;

/// <summary>
/// The catalogue's write side — specification §7.5.3 and §7.5.4.
/// </summary>
///
/// <remarks>
/// <para><b>Nothing here saves.</b> <c>Add</c> queues a row;
/// <see cref="Api.Abstractions.IUnitOfWork.SaveChangesAsync"/> writes it.
/// That split is not decoration: creating a dish writes <c>foods</c> and
/// then <c>food_nutrition</c>, and the second has a foreign key on the
/// first. The entities carry no navigation between them, so nothing infers
/// the order — the use case states it, by saving twice. If <c>Add</c> saved
/// as well, that order would move in here where the use case can no longer
/// see it.</para>
/// </remarks>
public interface IFoodRepository
{
    /// <summary>Does this category exist?</summary>
    Task<bool> CategoryExistsAsync(string categoryId, CancellationToken ct);

    /// <summary>
    /// Which of these tag ids are real <c>allergen</c> or <c>diet</c> tags.
    /// The caller reports the rest as invalid.
    /// </summary>
    Task<List<uint>> UsableTagIdsAsync(
        IReadOnlyCollection<uint> tagIds, CancellationToken ct);

    /// <summary>
    /// Has this user already got a dish of their own by this name?
    ///
    /// <para>Asked of the database rather than compared in C#, because
    /// <c>uq_owner_name</c> decides it under the column's collation — and a
    /// C# comparison would disagree with it about case and accents.</para>
    /// </summary>
    Task<bool> OwnedNameTakenAsync(
        string uid, string name, CancellationToken ct);

    /// <summary>
    /// The dish's id and role, if this user can see it at all.
    /// </summary>
    Task<(string Id, string DishRole)?> VisibleBriefAsync(
        string id, string uid, CancellationToken ct);

    /// <summary>
    /// Every other dish in this role that this user can see — the pool a
    /// block is measured against.
    /// </summary>
    Task<List<string>> OtherIdsInRoleAsync(
        string uid, string dishRole, string excludeFoodId, CancellationToken ct);

    /// <summary>The dish's own row, tracked, or <c>null</c>.</summary>
    Task<Foods?> FindAsync(string id, CancellationToken ct);

    /// <summary>This user's mark on a dish, tracked, or <c>null</c>.</summary>
    Task<UserFoodMarks?> FindMarkAsync(
        string uid, string foodId, CancellationToken ct);

    void Add(Foods food);
    void Add(FoodNutrition nutrition);
    void Add(FoodTags tag);
    void Add(UserFoodMarks mark);
    void Remove(UserFoodMarks mark);
}

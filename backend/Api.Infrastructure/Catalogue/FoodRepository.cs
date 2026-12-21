using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Catalogue;

/// <inheritdoc cref="IFoodRepository"/>
public sealed class FoodRepository(AppDbContext db) : IFoodRepository
{
    public Task<bool> CategoryExistsAsync(string categoryId, CancellationToken ct)
        => db.FoodCategories.AnyAsync(c => c.Id == categoryId, ct);

    public async Task<List<uint>> UsableTagIdsAsync(
        IReadOnlyCollection<uint> tagIds, CancellationToken ct)
        => await db.Tags
            .Where(t => tagIds.Contains(t.Id)
                        && (t.TagType == "allergen" || t.TagType == "diet"))
            .Select(t => t.Id)
            .ToListAsync(ct);

    public Task<bool> OwnedNameTakenAsync(
        string uid, string name, CancellationToken ct)
        => db.Foods.AnyAsync(f => f.OwnerId == uid && f.Name == name, ct);

    public async Task<(string Id, string DishRole)?> VisibleBriefAsync(
        string id, string uid, CancellationToken ct)
    {
        var row = await db.Foods
            .Where(f => f.Id == id
                        && f.IsActive
                        && (f.OwnerId == null || f.OwnerId == uid))
            .Select(f => new { f.Id, f.DishRole })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Id, row.DishRole);
    }

    // The role's ids, intersected in memory by the caller. The other way
    // round -- sending the safe pool into the query -- puts a couple of
    // hundred UUIDs into an `IN` list to answer a question about one role,
    // which holds only a fraction of the catalogue.
    public async Task<List<string>> OtherIdsInRoleAsync(
        string uid, string dishRole, string excludeFoodId, CancellationToken ct)
        => await db.Foods
            .Where(f => f.IsActive
                        && f.DishRole == dishRole
                        && f.Id != excludeFoodId
                        && (f.OwnerId == null || f.OwnerId == uid))
            .Select(f => f.Id)
            .ToListAsync(ct);

    public Task<Foods?> FindAsync(string id, CancellationToken ct)
        => db.Foods.FirstOrDefaultAsync(f => f.Id == id, ct);

    public Task<UserFoodMarks?> FindMarkAsync(
        string uid, string foodId, CancellationToken ct)
        => db.UserFoodMarks.FirstOrDefaultAsync(
            m => m.UserId == uid && m.FoodId == foodId, ct);

    public void Add(Foods food) => db.Foods.Add(food);
    public void Add(FoodNutrition nutrition) => db.FoodNutrition.Add(nutrition);
    public void Add(FoodTags tag) => db.FoodTags.Add(tag);
    public void Add(UserFoodMarks mark) => db.UserFoodMarks.Add(mark);
    public void Remove(UserFoodMarks mark) => db.UserFoodMarks.Remove(mark);
}

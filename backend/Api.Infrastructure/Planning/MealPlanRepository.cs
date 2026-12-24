using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Api.Ml;
using Microsoft.EntityFrameworkCore;

namespace Api.Planning;

/// <inheritdoc cref="IMealPlanRepository"/>
public sealed class MealPlanRepository(AppDbContext db) : IMealPlanRepository
{
    public Task<MealPlans?> FindByDateAsync(
        string uid, DateOnly day, CancellationToken ct)
        => db.MealPlans.FirstOrDefaultAsync(
            p => p.UserId == uid && p.PlanDate == day, ct);

    public Task<MealPlans?> FindAsync(string id, CancellationToken ct)
        => db.MealPlans.FirstOrDefaultAsync(p => p.Id == id, ct);

    public Task<MealPlanItems?> FindItemAsync(string id, CancellationToken ct)
        => db.MealPlanItems.FirstOrDefaultAsync(i => i.Id == id, ct);

    public async Task<List<string>> EatenMealTypesAsync(
        string planId, CancellationToken ct)
        => await db.MealPlanItems
            .Where(i => i.MealPlanId == planId
                        && i.Status == MealItemStatus.Eaten)
            .Select(i => i.MealType)
            .Distinct()
            .ToListAsync(ct);

    public async Task<List<MealPlanItems>> ItemsOfMealsAsync(
        string planId, IReadOnlyCollection<string> mealTypes,
        CancellationToken ct)
        => await db.MealPlanItems
            .Where(i => i.MealPlanId == planId
                        && mealTypes.Contains(i.MealType))
            .ToListAsync(ct);

    public async Task<List<string>> FoodIdsInPlanAsync(
        string planId, CancellationToken ct)
        => await db.MealPlanItems
            .Where(i => i.MealPlanId == planId)
            .Select(i => i.FoodId)
            .Distinct()
            .ToListAsync(ct);

    public async Task<List<string>> EatenFoodIdsOnAsync(
        string uid, DateOnly day, CancellationToken ct)
        => await db.FoodDiary
            .Where(d => d.UserId == uid && d.AteOn == day)
            .Select(d => d.FoodId)
            .Distinct()
            .ToListAsync(ct);

    public Task<uint?> ModelIdOfVersionAsync(
        string version, CancellationToken ct)
        => db.MlModels
            .Where(m => m.Version == version)
            .Select(m => (uint?)m.Id)
            .FirstOrDefaultAsync(ct);

    public Task<string?> DishRoleOfAsync(string foodId, CancellationToken ct)
        => db.Foods
            .Where(f => f.Id == foodId)
            .Select(f => f.DishRole)
            .FirstOrDefaultAsync(ct);

    public async Task<List<string>> VisibleIdsInRoleAsync(
        string uid, string role, string excludeFoodId, CancellationToken ct)
        => await db.Foods
            .Where(f => f.DishRole == role
                        && f.IsActive
                        && f.Id != excludeFoodId
                        && (f.OwnerId == null || f.OwnerId == uid))
            .Select(f => f.Id)
            .ToListAsync(ct);

    public Task<Foods?> FindVisibleFoodAsync(
        string id, string uid, CancellationToken ct)
        => db.Foods
            .Where(f => f.Id == id
                        && f.IsActive
                        && (f.OwnerId == null || f.OwnerId == uid))
            .FirstOrDefaultAsync(ct);

    public Task<FoodDiary?> FindDiaryLineAsync(
        string uid, string foodId, DateOnly day, string mealType,
        CancellationToken ct)
        => db.FoodDiary.FirstOrDefaultAsync(
            d => d.UserId == uid
                 && d.FoodId == foodId
                 && d.AteOn == day
                 && d.MealType == mealType,
            ct);

    public Task<Dictionary<string, FoodNutrition>> NutritionByFoodAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct)
        => MealPlanMapper.NutritionByFood(db, ids.ToList(), ct);

    public Task<Dictionary<string, FoodCard>> CardsAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct)
        => FoodCardReader.ReadAsync(db, ids.ToList(), ct);

    public Task<decimal> EnergyOnPlateAsync(
        string planId, CancellationToken ct)
        => MealPlanMapper.EnergyOnPlateAsync(db, planId, ct);

    public Task RecomputeActualsAsync(MealPlans plan, CancellationToken ct)
        => MealPlanMapper.RecomputeActualsAsync(db, plan, ct);

    public void WriteItems(
        MealPlans plan, MlPlanResponse result,
        IReadOnlyCollection<string> mealTypes, DateTime now)
        => MealPlanWriter.WriteItems(db, plan, result, mealTypes, now);

    public Task<MealPlanResponse> BuildAsync(
        MealPlans plan, List<NutrientViolationDto>? violations,
        CancellationToken ct)
        => MealPlanMapper.BuildAsync(db, plan, violations, ct);

    public void Add(MealPlans plan) => db.MealPlans.Add(plan);
    public void Remove(MealPlans plan) => db.MealPlans.Remove(plan);
    public void AddItem(MealPlanItems item) => db.MealPlanItems.Add(item);
    public void RemoveItems(IEnumerable<MealPlanItems> items)
        => db.MealPlanItems.RemoveRange(items);
    public void AddDiaryLine(FoodDiary entry) => db.FoodDiary.Add(entry);
}

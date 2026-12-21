using Api.Data;
using Api.Entities;
using Api.Planning;
using Microsoft.EntityFrameworkCore;

namespace Api.Diary;

/// <inheritdoc cref="IDiaryRepository"/>
public sealed class DiaryRepository(AppDbContext db) : IDiaryRepository
{
    public Task<FoodNutrition?> NutritionAsync(
        string foodId, CancellationToken ct)
        => db.FoodNutrition.FirstOrDefaultAsync(n => n.FoodId == foodId, ct);

    public Task<bool> FoodExistsAsync(string foodId, CancellationToken ct)
        => db.Foods.AnyAsync(f => f.Id == foodId, ct);

    public Task<bool> HasLineAsync(
        string uid, string foodId, DateOnly ateOn, string mealType,
        string? excludeId, CancellationToken ct)
        => db.FoodDiary.AnyAsync(
            d => d.UserId == uid
                 && d.FoodId == foodId
                 && d.AteOn == ateOn
                 && d.MealType == mealType
                 && (excludeId == null || d.Id != excludeId),
            ct);

    public Task<FoodDiary?> FindAsync(string id, CancellationToken ct)
        => db.FoodDiary.FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<List<FoodDiary>> LinesOnAsync(
        string uid, DateOnly day, CancellationToken ct)
        => await db.FoodDiary
            .Where(d => d.UserId == uid && d.AteOn == day)
            .ToListAsync(ct);

    public Task<DateTime?> RatedAtOrAfterAsync(
        string uid, string foodId, DateTime since, CancellationToken ct)
        => db.Feedbacks
            .Where(f => f.UserId == uid
                        && f.FoodId == foodId
                        && f.CreatedAt >= since)
            .OrderBy(f => f.CreatedAt)
            .Select(f => (DateTime?)f.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<List<MealPlanItems>> PlannedEatenAsync(
        string uid, DateOnly day, string mealType, string foodId,
        CancellationToken ct)
        => await db.MealPlanItems
            .Join(db.MealPlans, i => i.MealPlanId, p => p.Id,
                  (i, p) => new { Item = i, Plan = p })
            .Where(x => x.Plan.UserId == uid
                        && x.Plan.PlanDate == day
                        && x.Item.MealType == mealType
                        && x.Item.FoodId == foodId
                        && x.Item.Status == MealItemStatus.Eaten)
            .Select(x => x.Item)
            .ToListAsync(ct);

    public Task<MealPlans?> PlanOnAsync(
        string uid, DateOnly day, CancellationToken ct)
        => db.MealPlans.FirstOrDefaultAsync(
            p => p.UserId == uid && p.PlanDate == day, ct);

    public Task<Dictionary<string, FoodNutrition>> NutritionByFoodAsync(
        IReadOnlyCollection<string> foodIds, CancellationToken ct)
        => MealPlanMapper.NutritionByFood(db, foodIds.ToList(), ct);

    public void Add(FoodDiary entry) => db.FoodDiary.Add(entry);
    public void Remove(FoodDiary entry) => db.FoodDiary.Remove(entry);
}

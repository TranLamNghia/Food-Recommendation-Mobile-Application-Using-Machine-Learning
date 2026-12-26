using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Api.Nutrition;
using Api.Planning;
using Microsoft.EntityFrameworkCore;

namespace Api.Diary;

/// <summary>
/// The reads behind <c>GET /api/v1/diary</c> — specification §7.7.1 — and
/// the four gathered lookups its three sibling endpoints share.
/// </summary>
///
/// <remarks>
/// <para>The second lift out of <see cref="FoodDiaryController"/>, after
/// <c>DiarySummaryReader</c> took the day summary. The pattern is the same:
/// the request has already been validated and refused where it had to be,
/// so what is left reads rows and shapes them.</para>
///
/// <para><see cref="ReadAsync"/> and <see cref="DiaryView"/> are shared by
/// §7.7.1, §7.7.2 and §7.7.3, which all answer with
/// <c>DiaryEntryDto</c>. They gather once per request rather than once per
/// entry: a 90-day range is a few hundred lines, and four queries beat four
/// hundred.</para>
/// </remarks>
public sealed class DiaryViewReader(AppDbContext db) : IDiaryViewReader
{
    /// <summary>
    /// A range of the diary, grouped by day.
    /// </summary>
    public async Task<FoodDiaryResponse> RangeAsync(
        string uid,
        DateOnly start,
        DateOnly end,
        string? mealType,
        CancellationToken ct)
    {
        var q = db.FoodDiary.Where(
            d => d.UserId == uid && d.AteOn >= start && d.AteOn <= end);
        if (mealType is not null)
        {
            q = q.Where(d => d.MealType == mealType);
        }

        // `Id` last so the order is total: two entries written in the same
        // second would otherwise come back in whatever order the database
        // felt like, and a list that reshuffles between two identical
        // requests is the kind of thing that looks like a data bug.
        var rows = await q
            .OrderBy(d => d.AteOn)
            .ThenBy(d => d.CreatedAt)
            .ThenBy(d => d.Id)
            .ToListAsync(ct);

        var view = await ReadAsync(uid, rows, start, end, ct);

        var days = rows
            .GroupBy(r => r.AteOn)
            .OrderBy(g => g.Key)
            .Select(g => new DiaryDayDto
            {
                Date = g.Key,
                TotalCaloriesKcal = Figures.Round2(
                    g.Sum(r => view.Calories(r) ?? 0m)),
                Entries = g.Select(view.Entry).ToList(),
            })
            .ToList();

        return new FoodDiaryResponse
        {
            From = start,
            To = end,
            Days = days,
        };
    }

    /// <summary>
    /// Everything the entries of a response need that is not on the row
    /// itself: the food card, the energy, whether the dish was planned, and
    /// whether a rating has locked the line.
    ///
    /// <para>Gathered once per request rather than per entry — a 90-day range
    /// is a few hundred lines, and four queries beat four hundred.</para>
    /// </summary>
    public async Task<DiaryView> ReadAsync(
        string uid,
        IReadOnlyCollection<FoodDiary> rows,
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        var foodIds = rows.Select(r => r.FoodId).Distinct().ToList();

        var cards = await FoodCardReader.ReadAsync(db, foodIds, ct);
        var nutrition = await MealPlanMapper.NutritionByFood(
            db, foodIds, ct);

        var plannedRows = await db.MealPlanItems
            .Join(db.MealPlans, i => i.MealPlanId, p => p.Id,
                  (i, p) => new { Item = i, Plan = p })
            .Where(x => x.Plan.UserId == uid
                        && x.Plan.PlanDate >= from
                        && x.Plan.PlanDate <= to)
            .Select(x => new
            {
                x.Plan.PlanDate,
                x.Item.MealType,
                x.Item.FoodId,
            })
            .Distinct()
            .ToListAsync(ct);

        var planned = plannedRows
            .Select(x => (x.PlanDate, x.MealType, x.FoodId))
            .ToHashSet();

        // The latest rating per food, which answers three questions: whether
        // the food has ever been rated, whether a rating is at or after a
        // given line — see `LockedBy` for why the comparison is on time —
        // and how many stars to draw.
        //
        // The stars are grouped on this side rather than in SQL. Taking the
        // row with the greatest `created_at` per group is a window function
        // or a correlated subquery, and §7.8.1 writes a NEW row every time
        // a dish is rated, so the set is small: the foods of one diary
        // range, times the handful of times each was rated.
        var ratedRows = await db.Feedbacks
            .Where(f => f.UserId == uid && foodIds.Contains(f.FoodId))
            .Select(f => new { f.FoodId, f.CreatedAt, f.Rating })
            .ToListAsync(ct);

        var rated = ratedRows
            .GroupBy(x => x.FoodId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var newest = g
                        .OrderByDescending(x => x.CreatedAt)
                        .ThenByDescending(x => x.Rating)
                        .First();
                    return (newest.CreatedAt, (int)newest.Rating);
                });

        return new DiaryView(cards, nutrition, planned, rated);
    }

}

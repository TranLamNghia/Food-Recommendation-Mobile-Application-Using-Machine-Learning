using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Api.Planning;
using Microsoft.EntityFrameworkCore;

namespace Api.Feedback;

/// <inheritdoc cref="IFeedbackReader"/>
public sealed class FeedbackReader(AppDbContext db) : IFeedbackReader
{
    public async Task<(string Id, string Name)?> FoodBriefAsync(
        string foodId, CancellationToken ct)
    {
        var row = await db.Foods
            .Where(f => f.Id == foodId)
            .Select(f => new { f.Id, f.Name })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Id, row.Name);
    }

    public Task<bool> WasSuggestedAsync(
        string uid, string foodId, CancellationToken ct)
        => db.MealPlanItems
            .Join(db.MealPlans, i => i.MealPlanId, p => p.Id,
                  (i, p) => new { Item = i, Plan = p })
            .AnyAsync(x => x.Plan.UserId == uid && x.Item.FoodId == foodId, ct);

    public Task<bool> WasEatenAsync(
        string uid, string foodId, CancellationToken ct)
        => db.FoodDiary.AnyAsync(
            d => d.UserId == uid && d.FoodId == foodId, ct);

    public Task<Feedbacks?> FindMineAsync(
        string uid, string id, CancellationToken ct)
        => db.Feedbacks.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == id && f.UserId == uid, ct);

    public async Task<FeedbackPageResponse> MineAsync(
        string uid, string? foodId, int page, int pageSize, CancellationToken ct)
    {
        var q = db.Feedbacks.Where(f => f.UserId == uid);
        if (foodId is { Length: > 0 })
        {
            q = q.Where(f => f.FoodId == foodId);
        }

        var total = await q.CountAsync(ct);

        // Newest first, and `Id` to break a tie: ratings of a whole meal
        // arrive in the same second, and without a total order the same page
        // can come back in two different arrangements — which with `Skip`
        // means a row appearing on two pages while another appears on none.
        //
        // No `StringComparer.Ordinal` here. It is what the in-memory sorts
        // in `MealPlanMapper` pass, but inside an EF query it cannot be
        // translated and MySQL raises it as a 500 at run time rather than a
        // compile error. The database's own collation on a CHAR(36) UUID is
        // deterministic, which is all a stable page needs.
        var rows = await q
            .OrderByDescending(f => f.CreatedAt)
            .ThenBy(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var cards = await FoodCardReader.ReadAsync(
            db, rows.Select(r => r.FoodId).Distinct().ToList(), ct);

        return new FeedbackPageResponse
        {
            Items = rows.Select(r => new FeedbackItemDto
            {
                Id = r.Id,
                Food = MealPlanFigures.Brief(r.FoodId, cards),
                Rating = r.Rating,
                Comment = r.Comment,
                CreatedAt = r.CreatedAt,
            }).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0
                ? 0
                : (int)Math.Ceiling(total / (double)pageSize),
        };
    }
}

/// <inheritdoc cref="IFeedbackRepository"/>
public sealed class FeedbackRepository(AppDbContext db) : IFeedbackRepository
{
    public void Add(Feedbacks entry) => db.Feedbacks.Add(entry);
}

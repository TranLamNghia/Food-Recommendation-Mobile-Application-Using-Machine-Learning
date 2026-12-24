using Api.Catalogue;
using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Onboarding;

/// <inheritdoc cref="ISurveyReader"/>
public sealed class SurveyReader(AppDbContext db) : ISurveyReader
{
    public async Task<DateTime?> OnboardingCompletedAtAsync(
        string uid, CancellationToken ct)
        => await db.Users
            .Where(u => u.Id == uid)
            .Select(u => u.OnboardingCompletedAt)
            .FirstOrDefaultAsync(ct);

    public Task<bool> HasProfileAsync(string uid, CancellationToken ct)
        => db.HealthProfiles.AnyAsync(h => h.UserId == uid, ct);

    public async Task<List<string>> VisibleFoodIdsAsync(
        IReadOnlyCollection<string> ids, string uid, CancellationToken ct)
        => await db.Foods
            .Where(f => ids.Contains(f.Id)
                        && f.IsActive
                        && (f.OwnerId == null || f.OwnerId == uid))
            .Select(f => f.Id)
            .ToListAsync(ct);

    public Task<Dictionary<string, FoodCard>> CardsAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct)
        => FoodCardReader.ReadAsync(db, ids.ToList(), ct);

    /// <summary>
    /// Reads the nutrition behind this session's swipes and the catalogue's
    /// own averages, and hands both to <see cref="TasteSummaryBuilder"/>.
    ///
    /// <para>Both sides go through <see cref="Facts"/>, so the user's average
    /// and the reference it is compared against are computed by the same
    /// arithmetic. Two expressions for "sodium per gram" is how a comparison
    /// ends up measuring the difference between two formulas.</para>
    /// </summary>
    public async Task<TasteSummaryDto> TasteSummaryAsync(
        string uid, List<SurveySwipeDto> swipes, CancellationToken ct)
    {
        var ids = swipes.Select(s => s.FoodId!).ToList();

        var swiped = await NutritionRows(f =>
                ids.Contains(f.Id)
                && (f.OwnerId == null || f.OwnerId == uid))
            .ToListAsync(ct);

        // The reference is the SHARED catalogue only. A private food's
        // figures are self-declared, so letting them move the average would
        // let one user's data change what every other user is told.
        var catalogue = await NutritionRows(f => f.IsActive
                                                 && f.OwnerId == null)
            .ToListAsync(ct);

        var factsById = swiped.ToDictionary(r => r.Id, Facts);
        var pairs = swipes
            .Where(s => factsById.ContainsKey(s.FoodId!))
            .Select(s => (s.Action!, factsById[s.FoodId!]))
            .ToList();

        var reference = catalogue.Select(Facts).ToList();
        var means = new TasteAxisMeans(
            Mean(reference, f => f.SaltyDensity),
            Mean(reference, f => f.SweetDensity),
            Mean(reference, f => f.FattyShare));

        return TasteSummaryBuilder.Build(pairs, means);
    }

    private IQueryable<NutritionRow> NutritionRows(
        System.Linq.Expressions.Expression<Func<Foods, bool>> where)
        => db.Foods
            .Where(where)
            .Join(db.FoodNutrition, f => f.Id, n => n.FoodId,
                  (f, n) => new { Food = f, Nutrition = n })
            .Join(db.FoodCategories, x => x.Food.CategoryId, c => c.Id,
                  (x, c) => new NutritionRow
                  {
                      Id = x.Food.Id,
                      CategoryName = c.Name,
                      SpiceLevel = x.Food.SpiceLevel,
                      ServingSizeG = x.Nutrition.ServingSizeG,
                      ProteinG = x.Nutrition.ProteinG,
                      CarbsG = x.Nutrition.CarbsG,
                      FatG = x.Nutrition.FatG,
                      SugarG = x.Nutrition.SugarG,
                      SodiumMg = x.Nutrition.SodiumMg,
                  });

    private sealed record NutritionRow
    {
        public string Id { get; init; } = string.Empty;
        public string CategoryName { get; init; } = string.Empty;
        public byte SpiceLevel { get; init; }
        public ushort ServingSizeG { get; init; }
        public decimal ProteinG { get; init; }
        public decimal CarbsG { get; init; }
        public decimal FatG { get; init; }
        public decimal? SugarG { get; init; }
        public decimal? SodiumMg { get; init; }
    }

    /// <summary>
    /// One row reduced to the three measured taste axes.
    ///
    /// <para>A <c>null</c> stays <c>null</c>: a food with no sodium figure is
    /// left out of the salt average rather than counted as unsalted. Same for
    /// a zero serving weight, which would otherwise divide by zero and give
    /// an infinity that propagates through every later average.</para>
    /// </summary>
    private static TasteFacts Facts(NutritionRow r)
    {
        var grams = (double)r.ServingSizeG;
        var energy = (double)(r.ProteinG * 4 + r.CarbsG * 4 + r.FatG * 9);
        return new TasteFacts(
            CategoryName: r.CategoryName,
            SpiceLevel: r.SpiceLevel,
            SaltyDensity: grams > 0 && r.SodiumMg is { } sodium
                ? (double)sodium / grams
                : null,
            SweetDensity: grams > 0 && r.SugarG is { } sugar
                ? (double)sugar / grams
                : null,
            FattyShare: energy > 0
                ? (double)r.FatG * 9 / energy
                : null);
    }

    private static double? Mean(
        IReadOnlyList<TasteFacts> foods, Func<TasteFacts, double?> pick)
    {
        var values = foods.Select(pick)
            .Where(v => v is not null)
            .Select(v => v!.Value)
            .ToList();
        return values.Count == 0 ? null : values.Average();
    }
}

/// <inheritdoc cref="ISurveyRepository"/>
public sealed class SurveyRepository(AppDbContext db) : ISurveyRepository
{
    public Task ClearSessionAsync(
        string uid, string sessionId, CancellationToken ct)
        => db.Interactions
            .Where(i => i.UserId == uid && i.SessionId == sessionId)
            .ExecuteDeleteAsync(ct);

    public void Add(Interactions swipe) => db.Interactions.Add(swipe);
}

using Api.Entities;

namespace Api.Diary;

/// <summary>The food diary — specification §7.7.</summary>
public interface IDiaryRepository
{
    /// <summary>The dish's nutrition row, or <c>null</c>.</summary>
    Task<FoodNutrition?> NutritionAsync(string foodId, CancellationToken ct);

    /// <summary>Does the dish exist at all? Asked only to word a 404.</summary>
    Task<bool> FoodExistsAsync(string foodId, CancellationToken ct);

    /// <summary>
    /// Is there already a line for this (day, meal, food)?
    ///
    /// <para>One line per combination. §8.4 counts a planned dish as eaten
    /// by joining on exactly those four columns, so a second row would count
    /// one meal twice in the compliance figure. Eating two servings is a
    /// portion, not a second line.</para>
    /// </summary>
    Task<bool> HasLineAsync(
        string uid, string foodId, DateOnly ateOn, string mealType,
        string? excludeId, CancellationToken ct);

    /// <summary>One line by id, tracked, whoever it belongs to.</summary>
    Task<FoodDiary?> FindAsync(string id, CancellationToken ct);

    /// <summary>Every line this user wrote on a day.</summary>
    Task<List<FoodDiary>> LinesOnAsync(
        string uid, DateOnly day, CancellationToken ct);

    /// <summary>
    /// When this food was rated at or after a line was written, if it was.
    ///
    /// <para>The test is <b>not</b> "has this food been rated" but "has it
    /// been rated at or after this line", and the difference matters:
    /// someone who rated a dish last week, eats it again today and taps
    /// "eaten" by mistake must still be able to undo today's tap.</para>
    /// </summary>
    Task<DateTime?> RatedAtOrAfterAsync(
        string uid, string foodId, DateTime since, CancellationToken ct);

    /// <summary>
    /// The plan rows this line came from, tracked, so taking the line back
    /// can hand the dish to the plan again. Only <c>eaten</c> ones: a dish
    /// also marked <c>kept</c> or <c>skipped</c> is a separate statement.
    /// </summary>
    Task<List<MealPlanItems>> PlannedEatenAsync(
        string uid, DateOnly day, string mealType, string foodId,
        CancellationToken ct);

    /// <summary>The plan for a day, or <c>null</c>.</summary>
    Task<MealPlans?> PlanOnAsync(
        string uid, DateOnly day, CancellationToken ct);

    /// <summary>The nutrition rows for a set of dishes, by food id.</summary>
    Task<Dictionary<string, FoodNutrition>> NutritionByFoodAsync(
        IReadOnlyCollection<string> foodIds, CancellationToken ct);

    void Add(FoodDiary entry);
    void Remove(FoodDiary entry);
}

/// <summary>
/// The parts of a day summary that are not simple sums over the diary —
/// §7.7.5.
/// </summary>
public interface IDiarySummaryReader
{
    /// <summary>
    /// The day's per-condition thresholds, or <c>null</c> when the ML
    /// service could not be asked.
    ///
    /// <para><c>null</c>, never an empty list, on failure. Empty means "no
    /// condition sets a threshold", and showing that to a hypertensive user
    /// whose thresholds merely failed to load would be telling them there is
    /// nothing to watch.</para>
    /// </summary>
    Task<List<ConditionLimitDto>?> ConditionLimitsAsync(
        string uid, DateOnly day, CancellationToken ct);

    /// <summary>The micronutrient totals against the RDA reference.</summary>
    Task<List<MicronutrientDto>> MicronutrientsAsync(
        HealthProfiles profile, DateOnly day, List<FoodDiary> rows,
        Dictionary<string, FoodNutrition> nutrition, CancellationToken ct);

    /// <summary>How closely the day followed its plan.</summary>
    Task<PlanComplianceDto> ComplianceAsync(
        string uid, DateOnly day, MealPlans? plan, CancellationToken ct);
}

/// <summary>
/// The diary's read side: a range grouped by day, and the gathered lookups
/// the three write endpoints answer with.
/// </summary>
public interface IDiaryViewReader
{
    Task<FoodDiaryResponse> RangeAsync(
        string uid, DateOnly start, DateOnly end, string? mealType,
        CancellationToken ct);

    /// <summary>
    /// Everything the entries of a response need that is not on the row
    /// itself. Gathered once per request rather than per entry.
    /// </summary>
    Task<DiaryView> ReadAsync(
        string uid, IReadOnlyCollection<FoodDiary> rows, DateOnly from,
        DateOnly to, CancellationToken ct);
}

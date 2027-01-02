using Api.Catalogue;
using Api.Entities;
using Api.Ml;

namespace Api.Planning;

/// <summary>
/// The meal plan's store — specification §7.6.
/// </summary>
///
/// <remarks>
/// <para><b>Nothing here saves, and that is load-bearing for this slice
/// above all others.</b> Four of the five ordering-sensitive transactions in
/// this backend are here: a plan row must reach the database before its
/// items (the entities carry no navigation, so nothing infers the order and
/// the foreign key refuses the other one), and the totals must be recomputed
/// from the rows just written. The use case states that order by saving
/// between the steps; if these methods saved, the order would move in here
/// where the use case can no longer see it.</para>
///
/// <para><see cref="ReloadAsync"/> is not offered here —
/// <c>IUnitOfWork.ReloadAsync</c> does it, because
/// <c>calorie_deviation_pct</c> is <c>GENERATED ALWAYS … VIRTUAL</c> and
/// every slice that writes a plan has to read it back the same way.</para>
/// </remarks>
public interface IMealPlanRepository
{
    Task<MealPlans?> FindByDateAsync(
        string uid, DateOnly day, CancellationToken ct);
    Task<MealPlans?> FindAsync(string id, CancellationToken ct);
    Task<MealPlanItems?> FindItemAsync(string id, CancellationToken ct);

    /// <summary>
    /// This user's plans from a day on with nothing eaten in them, tracked.
    /// </summary>
    Task<List<MealPlans>> NotStartedFromAsync(
        string uid, DateOnly from, CancellationToken ct);

    /// <summary>Which meals of a plan already have something eaten in them.</summary>
    Task<List<string>> EatenMealTypesAsync(
        string planId, CancellationToken ct);

    /// <summary>The rows of these meals, tracked, for rebuilding them.</summary>
    Task<List<MealPlanItems>> ItemsOfMealsAsync(
        string planId, IReadOnlyCollection<string> mealTypes,
        CancellationToken ct);

    /// <summary>
    /// Every dish already on this plan — excluded from alternatives, so a
    /// dish is never suggested for two meals of the same day.
    /// </summary>
    Task<List<string>> FoodIdsInPlanAsync(
        string planId, CancellationToken ct);

    /// <summary>
    /// What this user has already eaten on a day, so the plan does not
    /// suggest a dish they have had.
    /// </summary>
    Task<List<string>> EatenFoodIdsOnAsync(
        string uid, DateOnly day, CancellationToken ct);

    /// <summary>
    /// Dishes this user's plans have already offered between two dates,
    /// <b>most recently served first</b>.
    /// </summary>
    /// <remarks>
    /// <para>Feeds the variety rule of <c>docs/PLAN_VARIETY.md</c>: a dish
    /// offered in the last few days is not offered again. Measured before
    /// the rule existed, a real account had been shown 52 different dishes
    /// over 39 days out of a catalogue of 771 — the same breakfast six days
    /// in seven — because every day was built from the same profile against
    /// the same catalogue, and nothing remembered yesterday.</para>
    ///
    /// <para>Served, not eaten: §D.4 of that note. A dish the user skipped
    /// would otherwise come back every single day, and being skipped is the
    /// clearest sign they did not want it.</para>
    ///
    /// <para>The order carries meaning. When honouring the rule would leave
    /// a dish role with too few choices, the ML service releases the dishes
    /// served <i>longest ago</i> first, so the rotation wraps round rather
    /// than the meal losing a serving — which is why this returns a sorted
    /// list and not a set.</para>
    /// </remarks>
    Task<List<string>> RecentlyServedFoodIdsAsync(
        string uid, DateOnly since, DateOnly until, CancellationToken ct);

    /// <summary>
    /// The <c>ml_models</c> id of a version string, or <c>null</c> when the
    /// model was deactivated between the scoring and this query.
    /// </summary>
    Task<uint?> ModelIdOfVersionAsync(string version, CancellationToken ct);

    /// <summary>A dish's role — what makes it interchangeable.</summary>
    Task<string?> DishRoleOfAsync(string foodId, CancellationToken ct);

    /// <summary>Every other dish in a role that this user can see.</summary>
    Task<List<string>> VisibleIdsInRoleAsync(
        string uid, string role, string excludeFoodId, CancellationToken ct);

    /// <summary>A dish this user may put into a plan, or <c>null</c>.</summary>
    Task<Foods?> FindVisibleFoodAsync(
        string id, string uid, CancellationToken ct);

    /// <summary>
    /// The diary line for this (day, meal, food), if there is one.
    ///
    /// <para>Matched on the natural key — <c>food_diary</c> has no
    /// <c>meal_plan_item_id</c> column on purpose, because a user eats
    /// things that were never in a plan, so this is the only join there
    /// is.</para>
    /// </summary>
    Task<FoodDiary?> FindDiaryLineAsync(
        string uid, string foodId, DateOnly day, string mealType,
        CancellationToken ct);

    Task<Dictionary<string, FoodNutrition>> NutritionByFoodAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct);

    Task<Dictionary<string, FoodCard>> CardsAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct);

    /// <summary>The energy of everything counted as on the plate today.</summary>
    Task<decimal> EnergyOnPlateAsync(string planId, CancellationToken ct);

    /// <summary>
    /// Recomputes the plan's <c>actual_*</c> columns from the rows now in
    /// it, <b>on the tracked row</b>. The caller saves.
    ///
    /// <para>From the rows, not from the ML answer, so that every later read
    /// and every replacement computes them the same way.</para>
    /// </summary>
    Task RecomputeActualsAsync(MealPlans plan, CancellationToken ct);

    /// <summary>Queues the dishes of an ML answer. The caller saves.</summary>
    void WriteItems(
        MealPlans plan, MlPlanResponse result,
        IReadOnlyCollection<string> mealTypes, DateTime now);

    /// <summary>§7.6's response body for a plan.</summary>
    Task<MealPlanResponse> BuildAsync(
        MealPlans plan, List<NutrientViolationDto>? violations,
        CancellationToken ct);

    void Add(MealPlans plan);
    void Remove(MealPlans plan);
    void AddItem(MealPlanItems item);
    void RemoveItems(IEnumerable<MealPlanItems> items);
    void AddDiaryLine(FoodDiary entry);
}

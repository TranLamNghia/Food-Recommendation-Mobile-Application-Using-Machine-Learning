using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Api.Nutrition;
using Api.Profile;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Planning;

/// <summary>
/// Asking the ML service for a day, and writing the answer down.
/// </summary>
///
/// <remarks>
/// <para>One body for every caller, so the whole-day build, the one-meal
/// rebuild and the auto-generate cannot start reporting different things
/// about the same answer — above all the unmeasurable thresholds, which are
/// the line in the log that says a safety rule went unchecked.</para>
/// </remarks>
public sealed class PlanBuilder(
    IMealPlanRepository plans,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<PlanBuilder> log)
{
    public const double DefaultExplorationRatio = 0.30;

    /// <summary>
    /// How many days back a dish counts as recently served, for the variety
    /// rule of <c>docs/PLAN_VARIETY.md</c>.
    /// </summary>
    /// <remarks>
    /// Seven. Five was tried first and measured over 21 days: the rule
    /// held perfectly — no dish twice inside the window, not once in 191
    /// servings — but 53 of the 91 gaps between two showings of a dish were
    /// exactly six days. A dish comes back the first day it is allowed to,
    /// because the pick is still an argmax once the recent ones are out, so
    /// the plan settles into a cycle of <b>window + 1</b> days. At five that
    /// cycle was visible: six distinct snacks across three weeks.
    ///
    /// <para>Seven makes it an eight-day cycle, which no week repeats.</para>
    ///
    /// <para>Nothing in a full catalogue runs short at seven — the thinnest
    /// role, <c>drink</c>, has 54 dishes against at most seven exclusions.
    /// The release-the-oldest valve exists for the user whose allergies cut
    /// their safe catalogue down to a handful.</para>
    /// </remarks>
    public const int VarietyWindowDays = 7;

    /// <summary>
    /// How far the two sides may disagree about a day's energy before it is
    /// an error rather than rounding.
    /// </summary>
    public const decimal EnergyAgreementKcal = 1m;

    /// <summary>
    /// Asks the ML service for a day, or for some meals of one, and logs
    /// what the answer says about itself.
    /// </summary>
    public async Task<(MlPlanResponse? Result, UseCaseError? Error)>
        AskAsync(
            string uid, DateOnly day, double explorationRatio,
            IReadOnlyList<string>? mealTypes, CancellationToken ct,
            IReadOnlyCollection<string>? alsoExclude = null)
    {
        // What the user has already eaten today, so the plan does not
        // suggest a dish they have had.
        var eaten = await plans.EatenFoodIdsOnAsync(uid, day, ct);
        var exclude = alsoExclude is null
            ? eaten
            : eaten.Concat(alsoExclude).Distinct().ToList();

        // And what the last few days already offered — the variety rule of
        // `docs/PLAN_VARIETY.md`. Soft, and sent separately from `exclude`
        // because its ORDER is what lets the service release the oldest
        // dishes first when a role runs short.
        //
        // The window ends the day BEFORE the one being built: a rebuild of
        // today must not treat today's own dishes as a reason to avoid
        // them, or asking for a fresh breakfast twice would walk down the
        // ranking a serving at a time.
        var recent = await plans.RecentlyServedFoodIdsAsync(
            uid, day.AddDays(-VarietyWindowDays), day.AddDays(-1), ct);

        var answer = await ml.PlanAsync(
            new MlPlanRequest
            {
                UserId = uid,
                PlanDate = day.ToString("yyyy-MM-dd"),
                ExcludeFoodIds = exclude,
                RecentFoodIds = recent,
                ExplorationRatio = explorationRatio,
                MealTypes = mealTypes,
            },
            ct);
        if (!answer.Ok)
        {
            return (null, Report(answer.Failure!));
        }

        var result = answer.Required;

        foreach (var warning in result.Warnings)
        {
            log.LogInformation(
                "Plan {Day} for {User}: {Warning}", day, uid, warning);
        }
        if (result.UnenforceableTargets.Count > 0)
        {
            // Error level: a threshold that cannot be measured is a safety
            // rule nothing enforces. Today that is `purine_mg` for gout —
            // the catalogue has no figures for it — and the plan says so
            // rather than reporting the targets as met.
            log.LogError(
                "Plan {Day} for {User} has {Count} nutrient threshold(s) on "
                + "an unmeasurable nutrient, so they were NOT checked: "
                + "{Targets}",
                day, uid, result.UnenforceableTargets.Count,
                string.Join(", ", result.UnenforceableTargets));
        }

        return (result, null);
    }

    /// <summary>
    /// Asks for a whole day, writes it down, and returns §7.6.1's response.
    ///
    /// <para>ONE TRANSACTION for the plan and its dishes. Half a plan — a
    /// <c>meal_plans</c> row whose items failed to insert — would pass every
    /// later read as a real plan with an empty day in it, and
    /// <c>uq_user_date</c> would then block any attempt to build the day
    /// again.</para>
    /// </summary>
    public async Task<UseCaseResult<MealPlanResponse>> GenerateAsync(
        string uid, DateOnly day, double explorationRatio,
        CancellationToken ct)
    {
        var (result, error) = await AskAsync(
            uid, day, explorationRatio, mealTypes: null, ct);
        if (error is { } problem) return problem;

        // `model_id` from the version string. A version that matches no row
        // means the model was deactivated between the plan being scored and
        // this query, which is not worth failing a write over — the column
        // stays NULL and `generation_source` still records that a model took
        // part.
        uint? modelId = null;
        if (result!.ModelVersion is { } version)
        {
            modelId = await plans.ModelIdOfVersionAsync(version, ct);
            if (modelId is null)
            {
                log.LogWarning(
                    "The ML service scored plan {Day} with model {Version}, "
                    + "which is not in ml_models. meal_plans.model_id stays "
                    + "NULL.",
                    day, version);
            }
        }

        var now = Clock.Now;
        var plan = new MealPlans
        {
            Id = Guid.NewGuid().ToString(),
            UserId = uid,
            PlanDate = day,
            TargetCaloriesKcal = (ushort)Math.Clamp(
                Math.Round((decimal)result.TargetCaloriesKcal,
                           MidpointRounding.AwayFromZero),
                1, ushort.MaxValue),
            TargetProteinG = Figures.Round2(result.TargetProteinG),
            TargetCarbsG = Figures.Round2(result.TargetCarbsG),
            TargetFatG = Figures.Round2(result.TargetFatG),
            ExplorationRatio = Math.Round(
                (decimal)result.ExplorationRatio, 3,
                MidpointRounding.AwayFromZero),
            GenerationSource = Ml.GenerationSource.IsValid(
                result.GenerationSource)
                ? result.GenerationSource
                : Ml.GenerationSource.ContentBased,
            ModelId = modelId,
            Status = "active",
            GeneratedAt = now,
        };

        if (!Ml.GenerationSource.IsValid(result.GenerationSource))
        {
            log.LogError(
                "The ML service reported generationSource '{Source}', which "
                + "is not in the meal_plans ENUM. Stored as '{Fallback}' so "
                + "the write succeeds; the two sides disagree about the §8 "
                + "contract.",
                result.GenerationSource, Ml.GenerationSource.ContentBased);
        }

        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            plans.Add(plan);

            // SAVED ON ITS OWN, BEFORE THE ITEMS. The entities in
            // `Api.Domain/Entities` are generated from `db/schema.sql` and
            // carry no navigation properties, so EF Core does not know that
            // an item depends on its plan and is free to batch the inserts
            // in the other order — which MySQL then refuses on
            // `meal_plan_items_ibfk_1`. Two saves inside one transaction is
            // still one atomic write.
            await uow.SaveChangesAsync(ct);

            plans.WriteItems(plan, result, Enums.MealType, now);
            await uow.SaveChangesAsync(ct);

            // Totals from the rows just written, not from the ML answer, so
            // that every later read and every replacement computes them the
            // same way.
            await plans.RecomputeActualsAsync(plan, ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        // The two sides should agree on energy to the rounding. They are NOT
        // compared on protein, carbohydrate or fat: the ML service imputes a
        // missing macronutrient from its category's median so that a food
        // can be scored at all, while this side sums the columns as they
        // stand.
        var mlKcal = Figures.Round2(result.ActualCaloriesKcal);
        if (plan.ActualCaloriesKcal is { } ours
            && Math.Abs(ours - mlKcal) > EnergyAgreementKcal)
        {
            log.LogError(
                "Plan {PlanId}: the ML service assembled {MlKcal} kcal but "
                + "the stored portions add up to {OurKcal} kcal. Step 4 may "
                + "be scaling portions, which this backend writes as 1.00 "
                + "servings.",
                plan.Id, mlKcal, ours);
        }

        // `calorie_deviation_pct` is a GENERATED VIRTUAL column: the
        // database computes it on read, so the in-memory row still has the
        // old value (null) until it is reloaded.
        await uow.ReloadAsync(plan, ct);

        var violations = MealPlanFigures.Violations(result);
        if (violations.Count > 0)
        {
            log.LogWarning(
                "Plan {PlanId} breaches {Count} day-level nutrient "
                + "threshold(s): {Nutrients}. The plan is returned with them "
                + "listed rather than withheld.",
                plan.Id, violations.Count,
                string.Join(", ", violations.Select(v => v.Nutrient)));
        }

        return await plans.BuildAsync(plan, violations, ct);
    }

    /// <summary>
    /// Rebuilds some meals inside a plan, leaving every other meal exactly
    /// as it is.
    ///
    /// <para><b>The day stays the unit of measurement.</b> The ML service is
    /// asked for a subset of an existing day, so it keeps the meals it was
    /// not asked about and measures the ±10 % over the whole thing.</para>
    /// </summary>
    public async Task<UseCaseResult<MealPlanResponse>> RebuildMealsAsync(
        MealPlans plan, IReadOnlyList<string> mealTypes, CancellationToken ct)
    {
        var ofMeals = await plans.ItemsOfMealsAsync(plan.Id, mealTypes, ct);

        // The dishes currently in these meals are excluded, so a rebuild is
        // a DIFFERENT meal and not the same one again: the greedy pick is
        // deterministic, and a one-serving meal draws no exploration serving
        // either, so the same food would win every time.
        var current = ofMeals
            .Where(i => i.Status != MealItemStatus.Replaced)
            .Select(i => i.FoodId)
            .Distinct()
            .ToList();

        var (result, error) = await AskAsync(
            plan.UserId, plan.PlanDate,
            (double?)plan.ExplorationRatio ?? DefaultExplorationRatio,
            mealTypes, ct, alsoExclude: current);
        if (error is { } problem) return problem;

        var rebuilt = result!.Meals
            .Where(m => mealTypes.Contains(m.MealType))
            .SelectMany(m => m.Items)
            .ToList();
        if (rebuilt.Count == 0)
        {
            // Nothing else fits these meals' roles once the current dishes
            // are excluded. The old meals are left exactly as they were: an
            // empty meal would be a worse answer than the one the user
            // already had, and deleting the rows first and discovering this
            // afterwards is how a plan ends up with a hole in it.
            return new UseCaseError(
                409, ErrorCode.NoFeasiblePlan,
                mealTypes.Count == 1
                    ? "Không còn món nào khác phù hợp cho bữa này, nên thực "
                      + "đơn được giữ nguyên"
                    : "Không còn món nào khác phù hợp cho những bữa chưa ăn, "
                      + "nên thực đơn được giữ nguyên");
        }

        var now = Clock.Now;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            // The `replaced` rows of these meals stay. They are the record
            // of a swap the user made, and §4.6 reads them as a rejection of
            // the old dish — deleting them would erase a training signal
            // because the meal was re-rolled afterwards.
            plans.RemoveItems(ofMeals
                .Where(i => i.Status != MealItemStatus.Replaced)
                .ToList());
            await uow.SaveChangesAsync(ct);

            plans.WriteItems(plan, result, mealTypes, now);
            await uow.SaveChangesAsync(ct);

            await plans.RecomputeActualsAsync(plan, ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        await uow.ReloadAsync(plan, ct);

        var violations = MealPlanFigures.Violations(result);
        if (plan.CalorieDeviationPct is { } deviation
            && Math.Abs(deviation) > MealPlanFigures.ToleranceP)
        {
            // Allowed, and written down. The user asked for this rebuild;
            // the day's figure is what it is, and a plan that quietly
            // reported itself as within tolerance would be the dishonest
            // option.
            log.LogInformation(
                "Plan {PlanId}: {Meals} rebuilt and the day is now "
                + "{Deviation} % from its energy target, outside the ±10 % "
                + "the proposal commits to. The plan is kept and reports "
                + "withinTolerance = false.",
                plan.Id, string.Join("+", mealTypes), deviation);
        }

        return await plans.BuildAsync(plan, violations, ct);
    }

    private UseCaseError Report(MlFailure failure)
    {
        log.Log(
            failure.IsSystemFault() ? LogLevel.Error : LogLevel.Information,
            "Meal plan: {Detail}", failure.Detail);
        return failure.ToUseCaseError();
    }
}

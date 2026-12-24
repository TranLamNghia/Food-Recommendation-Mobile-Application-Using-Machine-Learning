namespace Api.Ml;

/// <summary>
/// The backend's side of the ML service — the four internal endpoints of
/// specification §8.
///
/// <para>Before this interface existed, <c>grep -rn "HttpClient"
/// backend/Api</c> returned nothing: the recommendation pipeline was built
/// in <c>ml/</c> and reachable from a Python command line, but not from the
/// server the app calls. This is that seam.</para>
///
/// <para><b>No method throws for a service that is down.</b> Every one
/// returns <see cref="MlResult{T}"/>, because specification §8.1 makes
/// carrying on without the ML layer a requirement, not an error path: the
/// backend still builds a meal plan and records
/// <c>generation_source = "rule_based"</c>. Callers branch on
/// <see cref="MlFailure.IsDegradable"/> — and must NOT degrade on a failure
/// that says otherwise, above all
/// <see cref="MlFailureKind.NoScoreableCandidate"/>, which is the F1 safety
/// layer speaking.</para>
/// </summary>
public interface IMlClient
{
    /// <summary>Step 3 — score a candidate set (§8.1).</summary>
    Task<MlResult<MlPredictResponse>> PredictAsync(
        MlPredictRequest request, CancellationToken ct = default);

    /// <summary>
    /// Step 4 — assemble one day's plan.
    ///
    /// <para>The answer is <b>not written anywhere</b> by the ML service.
    /// Persisting it into <c>meal_plans</c> and <c>meal_plan_items</c> is
    /// this backend's job, and so is the <c>409 MEAL_PLAN_EXISTS</c>
    /// rule.</para>
    /// </summary>
    Task<MlResult<MlPlanResponse>> PlanAsync(
        MlPlanRequest request, CancellationToken ct = default);

    /// <summary>
    /// §7.4.1 — the taste-survey deck for one user, as food ids in the order
    /// to ask about them.
    /// </summary>
    Task<MlResult<MlSurveyDeckResponse>> SurveyDeckAsync(
        MlSurveyDeckRequest request, CancellationToken ct = default);

    /// <summary>
    /// §7.4 — how many foods a set of conditions would leave, for the
    /// onboarding filter screen. Reads nothing saved and writes nothing.
    /// </summary>
    Task<MlResult<MlCandidateCountResponse>> CandidateCountAsync(
        MlCandidateCountRequest request, CancellationToken ct = default);

    /// <summary>
    /// What an UNSAVED condition rule would leave of the catalogue — the
    /// dry run §7.11.8 requires before a rule may be stored.
    ///
    /// <para>It lives in the ML service because F1 does: evaluating a
    /// hypothetical rule in C# would be a second implementation of the
    /// safety filter, and the second one is the one nothing compares.</para>
    /// </summary>
    Task<MlResult<MlRulePreviewResponse>> RulePreviewAsync(
        MlRulePreviewRequest request, CancellationToken ct = default);

    /// <summary>
    /// §7.5 — which of these foods the F1 filter excludes for this user, and
    /// under which rule. Cheaper than <see cref="PredictAsync"/> when only
    /// safety is wanted: nothing is scored and no model is loaded.
    /// </summary>
    /// <summary>
    /// §4.3's per-day thresholds for one person and one day, with how much
    /// of each is used up. See <see cref="MlDailyLimit"/> on why this is
    /// asked rather than computed.
    /// </summary>
    Task<MlResult<MlDailyLimitsResponse>> DailyLimitsAsync(
        MlDailyLimitsRequest request, CancellationToken ct = default);

    Task<MlResult<MlFoodSafetyResponse>> FoodSafetyAsync(
        MlFoodSafetyRequest request, CancellationToken ct = default);

    /// <summary>
    /// Rebuild a user's preference vector (§8.2). Call it after onboarding
    /// finishes, and when <c>featureVersion</c> changes.
    /// </summary>
    Task<MlResult<MlRebuildResponse>> RebuildProfileAsync(
        string userId, CancellationToken ct = default);

    /// <summary>
    /// Rebuild the training set, asynchronously (§8.3). A <c>202</c> means
    /// the job started.
    ///
    /// <para>Must finish before <see cref="TrainAsync"/> is worth calling:
    /// training fits a model to a <c>dataset_version</c> that already
    /// exists, so without this the same frozen rows are refitted and every
    /// rating collected since the last build stays invisible to the model.
    /// The ML service holds <b>one lock across both</b>, so calling them
    /// back to back answers <c>409</c>.</para>
    /// </summary>
    Task<MlResult<MlBuildDatasetResponse>> BuildDatasetAsync(
        MlBuildDatasetRequest request, CancellationToken ct = default);

    /// <summary>
    /// Retrain, asynchronously (§8.4). A <c>202</c> means the job started,
    /// not that a model exists.
    /// </summary>
    Task<MlResult<MlTrainResponse>> TrainAsync(
        MlTrainRequest request, CancellationToken ct = default);

    /// <summary>
    /// Which model is serving (§8.4). Needs no key, and
    /// <c>status = "degraded"</c> is a <c>200</c>.
    /// </summary>
    Task<MlResult<MlHealthResponse>> HealthAsync(
        CancellationToken ct = default);
}

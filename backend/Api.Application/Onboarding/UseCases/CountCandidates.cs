using Api.Abstractions;
using Api.Catalogue;
using Api.Ml;
using Microsoft.Extensions.Logging;

namespace Api.Onboarding;

/// <summary>
/// The onboarding filter — specification §7.4.1: how much of the catalogue
/// is left as the user ticks conditions.
/// </summary>
public sealed class CountCandidates(
    ILookupReader lookup,
    IMlClient ml,
    ILogger<CountCandidates> log)
{
    /// <summary>
    /// How many conditions one request may carry. The catalogue has
    /// thirteen; the cap is there so a malformed client cannot send
    /// thousands and have the service build a query out of them.
    /// </summary>
    public const int MaxConditions = 50;

    public async Task<UseCaseResult<CandidateCountResponse>> HandleAsync(
        string uid, CandidateCountRequest req, CancellationToken ct)
    {
        var conditions = req.Conditions ?? [];

        var duplicates = conditions
            .GroupBy(c => c.ConditionId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key!.Value)
            .ToList();
        if (duplicates.Count > 0)
        {
            // Not harmless: the same condition twice at two severities would
            // apply the stricter one, and the screen would show a number the
            // user cannot account for from what they ticked.
            return UseCaseError.Invalid(
                "conditions",
                "conditionId lặp lại: " + string.Join(", ", duplicates));
        }

        // The ids are checked here rather than left to the ML service. That
        // service answers `CONDITION_NOT_FOUND`, which maps to "this backend
        // sent something impossible" and reaches the client as a 500 — right
        // for a backend bug, wrong for a client that sent an id the user
        // picked from a stale list. §7.2.5 validates the same field the same
        // way.
        var ids = conditions
            .Where(c => c.ConditionId is not null)
            .Select(c => c.ConditionId!.Value)
            .ToList();
        if (ids.Count > 0)
        {
            var known = await lookup.KnownConditionIdsAsync(ids, ct);
            var missing = ids.Except(known).ToList();
            if (missing.Count > 0)
            {
                return UseCaseError.Invalid(
                    "conditions",
                    "conditionId không tồn tại: " + string.Join(", ", missing));
            }
        }

        var answer = await ml.CandidateCountAsync(
            new MlCandidateCountRequest
            {
                // Sent so the user's own foods are inside the count. The
                // conditions applied are still only the ones above.
                UserId = uid,
                Conditions = conditions
                    .Select(c => new MlCondition
                    {
                        ConditionId = (int)c.ConditionId!.Value,
                        // A caller that omits the severity gets every rule
                        // of that condition, not some of them: a lower
                        // default would silently switch safety rules off
                        // for a field nobody filled in.
                        Severity = c.Severity ?? "severe",
                    })
                    .ToList(),
            },
            ct);

        if (answer.Failure is { } failure)
        {
            if (failure.IsSystemFault())
            {
                log.LogError("Onboarding filter: {Detail}", failure.Detail);
            }
            return failure.ToUseCaseError();
        }

        var counts = answer.Required;

        // The ML service's warnings are developer-facing English for the
        // log. What the user reads is built here, in Vietnamese, from the
        // structured fields — the same split as everywhere else in this API.
        foreach (var warning in counts.Warnings)
        {
            log.LogInformation(
                "Onboarding filter for {User}: {Warning}", uid, warning);
        }

        return new CandidateCountResponse
        {
            TotalFoods = counts.NFoodsTotal,
            RemainingFoods = counts.NFoods,
            RemovedFoods = Math.Max(0, counts.NFoodsTotal - counts.NFoods),
            ByDishRole = counts.ByRole,
            EmptyRequiredRoles = counts.EmptyRequiredRoles,
            EnoughForSurvey = counts.EnoughForDeck,
            SurveyDeckSize = counts.DeckSize,
            Notes = CandidateNotes.For(counts, conditions.Count),
        };
    }
}

using Api.Http;
using Microsoft.AspNetCore.Mvc;

namespace Api.Ml;

/// <summary>
/// Turns an <see cref="MlFailure"/> into the one error envelope of
/// specification §2.5.
///
/// <para><b>This is where the decision lives.</b> §8.1 originally had the
/// backend answer a failed <c>/predict</c> by building a meal plan from the
/// rules alone and recording
/// <c>generation_source = "rule_based"</c> — soft degradation, invisible to
/// the user. That was dropped: the user is now told the recommendation system
/// is unavailable and asked to try again. The reason is that a rule-based
/// plan looks exactly like a real one, so a backend quietly serving them
/// cannot be told apart from a working system, by the user or by anyone
/// reading the logs.</para>
///
/// <para>One place rather than a <c>switch</c> in every controller. The
/// mapping below is the difference between "the ML layer is down" and "the ML
/// layer answered, and the answer is no", and getting it wrong at a single
/// endpoint is the F1 safety filter failing open at that endpoint.</para>
///
/// <para>Note on language: every <c>message</c> here is Vietnamese, because
/// these are the <c>error.message</c> of §2.5 that end users read. The
/// English in <see cref="MlFailure.Detail"/> is developer-facing and is
/// <b>never</b> sent: it can carry a user id, a dataset version or a MySQL
/// error. It goes to the log, and the user gets the <c>traceId</c> that finds
/// it.</para>
/// </summary>
public static class MlFailureResponse
{
    /// <summary>
    /// The §2.5 response for a failed recommendation call.
    /// </summary>
    /// <param name="failure">What the ML client reported.</param>
    /// <param name="traceId">
    /// <c>HttpContext.TraceIdentifier</c> — the only thing that connects what
    /// the user saw to the line in the log.
    /// </param>
    /// <param name="foodsBeforeF1">
    /// From <see cref="MlPredictResponse.NFoodsBeforeF1"/> when it is known,
    /// for the <c>NO_FEASIBLE_PLAN</c> message. It is not known on this path
    /// — the call failed — so the caller passes it only if an earlier call
    /// reported it.
    /// </param>
    /// <summary>
    /// The §2.5 envelope for an ML failure.
    ///
    /// <para>Three lines, because the decision is not here: what each kind
    /// MEANS is <c>MlFailureMapping</c> in the application layer, where a
    /// use case can reach it. This only adds the trace id and the HTTP
    /// shape.</para>
    /// </summary>
    public static ObjectResult ToActionResult(
        this MlFailure failure, string traceId, int? foodsBeforeF1 = null)
    {
        var error = failure.ToUseCaseError(foodsBeforeF1);
        return ApiProblem.Make(
            error.Status, error.Code, error.Message, traceId);
    }

}

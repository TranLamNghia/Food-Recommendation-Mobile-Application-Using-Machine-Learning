using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Onboarding;

/// <summary>
/// The taste survey — specification §7.4.
///
/// <para>This is the cold-start answer: a new account has no history, so the
/// system asks. It runs <b>once in the lifetime of an account</b>; after it,
/// preference signals come from the daily meal plan itself — what the user
/// keeps, replaces, eats and rates (§7.6, §7.7, §7.8).</para>
///
/// <para><b>Two calls, not thirty.</b> The deck is fixed for the session, so
/// the app loads it once, swipes entirely offline, and sends the whole
/// session back in one request. There is deliberately no per-swipe endpoint
/// and no progress endpoint: the app already holds that state, and the
/// session is one event in the data.</para>
///
/// <para><b>Which layer does what.</b> The ML service picks the deck
/// (§7.4.1's "maximum diversity" is a traversal of the feature space, and
/// the F1 filter decides eligibility — both live in <c>ml/</c>) and builds
/// the preference vector with Rocchio (§8.2). This controller owns the
/// session id, the <c>interactions</c> rows, the
/// <c>onboarding_completed_at</c> stamp and everything the user sees. No F1
/// filter and no Rocchio is reimplemented here.</para>
///
/// <para><b>Where this departs from §7.4.2, and why.</b> The specification
/// asks for ① write the swipes, ② build the vector, ③ stamp the account, all
/// in <b>one transaction</b>. Step ② happens in another process with its own
/// database connection, which cannot see this one's uncommitted rows — so a
/// single transaction spanning all three is not available, whatever the code
/// looks like. What replaces it:</para>
///
/// <list type="bullet">
/// <item>the swipes are written and committed first, in one transaction, and
/// a re-submission of <b>the same</b> <c>sessionId</c> replaces them rather
/// than adding a second copy, so a retry is safe;</item>
/// <item>the account is stamped <b>only after</b> the vector exists. So the
/// state the specification was protecting against — an account marked as
/// onboarded with no preference profile — cannot occur. The state that can
/// occur is swipes stored with no stamp, which is the recoverable one: the
/// client sends the same body again.</item>
/// </list>
///
/// <para>Note on language: every <c>message</c> passed to <see cref="Fail"/>
/// is Vietnamese — it is the <c>error.message</c> of §2.5 that users read,
/// while <c>error.code</c> is the stable string the app branches on.</para>
/// </summary>
[ApiController]
[Route("api/v1/onboarding/survey")]
[Authorize]
public sealed class SurveyController(
    GetSurveyDeck deck,
    SubmitSurvey submit) : ApiController
{
    public const int DeckSizeMin = SurveySizes.DeckSizeMin;
    public const int DeckSizeMax = SurveySizes.DeckSizeMax;
    public const int DeckSizeDefault = SurveySizes.DeckSizeDefault;
    public const int MinOpinionated = SurveySizes.MinOpinionated;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.4.2 Draw the deck ──────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> GetDeck(
        [FromQuery] int size = DeckSizeDefault,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await deck.HandleAsync(uid, size, ct));
    }

    // ── 7.4.3 Submit the session ─────────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Submit(
        SurveySubmitRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await submit.HandleAsync(uid, req, ct));
    }
}

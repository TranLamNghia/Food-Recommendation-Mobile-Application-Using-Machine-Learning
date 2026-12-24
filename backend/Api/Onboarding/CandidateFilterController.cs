using Api.Shared;
using System.ComponentModel.DataAnnotations;
using Api.Http;
using Api.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Onboarding;

/// <summary>
/// The onboarding filter screen — how many foods are left after what the
/// user has declared so far.
///
/// <para><b>Why it exists.</b> The flow used to be: fill in everything, then
/// swipe thirty cards. A card could then be a food the user must not eat —
/// they had declared gout after the deck was drawn — and the swipe was spent
/// on a dish the system had already ruled out. Asking this endpoint after
/// each answer narrows the pool as the user answers, so the deck drawn at
/// the end satisfies every condition by construction.</para>
///
/// <para><b>Nothing is saved.</b> The conditions in the request are what the
/// user has ticked, not what is on file, and the ML service is told to ignore
/// <c>user_conditions</c> entirely. So the screen can be opened, changed and
/// abandoned, and the first view of it shows the whole catalogue even for a
/// user who already has conditions saved.</para>
///
/// <para><b>Only hard rules narrow the count.</b> A soft rule lowers a
/// food's score and leaves it eligible — the penalty on salty dishes for
/// hypertension, for one — so counting it here would tell the user a dish is
/// gone while the plan can still contain it. Four of the thirteen conditions
/// therefore remove nothing at all, and <see cref="CandidateCountResponse"/>
/// says so instead of leaving the user to wonder why the number did not
/// move.</para>
/// </summary>
[ApiController]
[Route("api/v1/onboarding/candidates")]
[Authorize]
public sealed class CandidateFilterController(
    CountCandidates count) : ApiController
{
    public const int MaxConditions = CountCandidates.MaxConditions;

    private string? UserId => User.FindFirst("sub")?.Value;

    [HttpPost("count")]
    public async Task<IActionResult> Count(
        CandidateCountRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await count.HandleAsync(uid, req, ct));
    }
}

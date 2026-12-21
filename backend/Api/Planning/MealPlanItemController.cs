using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Planning;

/// <summary>
/// One dish inside a plan — specification §7.6.4, §7.6.5 and §7.6.6.
///
/// <para>These three are where the feedback loop of §4.6 actually closes.
/// Until they existed the model could only ever learn from the onboarding
/// swipes, which carry the lowest label weight of the four sources (0.7);
/// what a user <b>keeps</b>, <b>replaces</b> and <b>eats</b> carries 0.6, and
/// eating plus rating carries 0.9 and 1.0. A plan that cannot be edited
/// produces no signal at all.</para>
///
/// <para><b>Every endpoint checks ownership.</b> The id in the route is a
/// <c>meal_plan_items.id</c>, which says nothing about who owns it, so each
/// one walks up to the plan and compares <c>user_id</c> with the token's
/// <c>sub</c> — §2.4. <see cref="Locate"/> is that walk, written once.</para>
///
/// <para>Note on language: every <c>message</c> is Vietnamese — §2.5's
/// <c>error.message</c>, which users read — and every value compared or
/// stored (<c>status</c>, <c>meal_type</c>, <c>dish_role</c>) is an ENUM code
/// that is never translated here.</para>
/// </summary>
[ApiController]
[Route("api/v1/meal-plan-items")]
[Authorize]
public sealed class MealPlanItemController(
    ListAlternatives alternatives,
    ReplacePlanItem replace,
    SetPlanItemStatus setStatus) : ApiController
{
    public const int AlternativesDefaultLimit = ListAlternatives.DefaultLimit;
    public const int AlternativesMaxLimit = ListAlternatives.MaxLimit;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.6.4 What else could go here ────────────────────────────────────

    [HttpGet("{id}/alternatives")]
    public async Task<IActionResult> Alternatives(
        string id,
        [FromQuery] int limit = AlternativesDefaultLimit,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await alternatives.HandleAsync(uid, id, limit, ct));
    }

    // ── 7.6.5 Replace it ─────────────────────────────────────────────────

    [HttpPut("{id}/replace")]
    public async Task<IActionResult> Replace(
        string id, ReplaceItemRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await replace.HandleAsync(uid, id, req, ct));
    }

    // ── 7.6.6 Mark what happened to it ───────────────────────────────────

    [HttpPatch("{id}/status")]
    public async Task<IActionResult> UpdateStatus(
        string id, UpdateItemStatusRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await setStatus.HandleAsync(uid, id, req, ct));
    }
}

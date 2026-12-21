using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Profile;

/// <summary>
/// The health profile and the declared conditions — specification §7.2.
///
/// <para>Transport only. The Step 1 arithmetic is <c>ProfileFigures</c> over
/// the formulas in <c>Api.Domain</c>, and every decision this endpoint makes
/// is in <c>Api.Application/Profile/UseCases</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/profile")]
[Authorize]
public sealed class ProfileController(
    GetProfile get,
    UpsertProfile upsert,
    GetNutritionTargets targets,
    GetMyConditions conditions,
    ReplaceMyConditions replace) : ApiController
{
    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.2.1 Read my profile ────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await get.HandleAsync(uid, ct));
    }

    // ── 7.2.2 Create or update the profile ───────────────────────────────

    [HttpPut]
    public async Task<IActionResult> Upsert(
        UpsertProfileRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        var result = await upsert.HandleAsync(uid, req, ct);
        if (result.Error is { } error)
        {
            return error.Field is { } field
                ? Invalid(field, error.Message)
                : Fail(error.Status, error.Code, error.Message);
        }
        var written = result.Value!;
        return written.Created
            ? StatusCode(StatusCodes.Status201Created, written.Body)
            : Ok(written.Body);
    }

    // ── 7.2.3 Read the nutrition targets ─────────────────────────────────

    [HttpGet("nutrition-targets")]
    public async Task<IActionResult> GetTargets(CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await targets.HandleAsync(uid, ct));
    }

    // ── 7.2.4 Read my conditions ─────────────────────────────────────────

    [HttpGet("conditions")]
    public async Task<IActionResult> GetConditions(
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        // A plain array, not paginated — this list has at most a few items.
        return Render(await conditions.HandleAsync(uid, ct));
    }

    // ── 7.2.5 Replace my conditions ──────────────────────────────────────

    [HttpPut("conditions")]
    public async Task<IActionResult> PutConditions(
        UpsertConditionsRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await replace.HandleAsync(uid, req, ct));
    }
}

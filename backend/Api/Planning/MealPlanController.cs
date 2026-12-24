using Api.Shared;
using Api.Http;
using Api.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Planning;

/// <summary>
/// The meal plan — specification §7.6.1, §7.6.2 and §7.6.3.
///
/// <para>This is where the whole algorithm becomes something a user can see.
/// Step 1 lives in <c>Api.Nutrition</c>, Steps 2 to 4 live in the ML service;
/// this controller asks for a day, writes it down, and owns it afterwards.
/// Until it existed, <c>meal_plans</c> had no rows at all: plans could be
/// assembled but not kept, which also meant none of the signals §4.6 learns
/// from — kept, replaced, eaten — could ever be recorded.</para>
///
/// <para><b>Who writes what.</b> The ML service writes the <c>ml_*</c>
/// tables and reads everything else; <c>meal_plans</c> and
/// <c>meal_plan_items</c> are written only here. That is what lets the
/// <c>409 MEAL_PLAN_EXISTS</c> rule, the ownership check and the
/// authentication sit in one place instead of being enforced twice.</para>
///
/// <para><b>No soft degradation.</b> §7.6.2 describes a backend that answers
/// <c>200</c> with <c>generationSource = "rule_based"</c> when the ML service
/// is silent. That was dropped deliberately: a rule-based plan looks exactly
/// like a real one, so a server quietly serving them is indistinguishable
/// from a working one — to the user, and to anyone reading the logs. An
/// unreachable ML service now produces <c>503 ML_UNAVAILABLE</c> and the app
/// shows "thử lại sau". <c>Api.Ml.MlFailureResponse</c> is where that
/// mapping lives, and <c>db/schema.sql</c> still accepts
/// <c>rule_based</c>.</para>
///
/// <para>Note on language: every <c>message</c> here is Vietnamese — the
/// <c>error.message</c> of §2.5 that users read — while <c>error.code</c> is
/// the stable string the app branches on.</para>
/// </summary>
[ApiController]
[Route("api/v1/meal-plans")]
[Authorize]
public sealed class MealPlanController(
    GetPlanByDate byDate,
    GeneratePlan generate,
    GetPlanById byId,
    RegenerateMeal regenerate) : ApiController
{
    public const double DefaultExplorationRatio =
        PlanBuilder.DefaultExplorationRatio;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.6.1 The plan of a day ──────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> GetByDate(
        [FromQuery] DateOnly? date,
        [FromQuery] bool autoGenerate = true,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await byDate.HandleAsync(uid, date, autoGenerate, ct));
    }

    // ── 7.6.2 Generate a plan ────────────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Generate(
        GeneratePlanRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await generate.HandleAsync(uid, req, ct),
            StatusCodes.Status201Created);
    }

    // ── 7.6.3 One plan by id ─────────────────────────────────────────────

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(
        string id, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await byId.HandleAsync(uid, id, ct));
    }

    // ── 7.6.2b Rebuild one meal of a day ─────────────────────────────────

    [HttpPost("{id}/meals/{mealType}")]
    public async Task<IActionResult> RegenerateMeal(
        string id, string mealType, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await regenerate.HandleAsync(uid, id, mealType, ct));
    }
}

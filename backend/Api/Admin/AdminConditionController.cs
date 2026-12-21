using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Admin;

/// <summary>
/// Reading the medical rule table and editing one rule — specification
/// §7.11.7 and §7.11.8.
///
/// <para><b>Why the edit is the most dangerous endpoint in the API.</b>
/// Every other admin write affects one record. This one affects what the
/// F1 safety filter does for everybody with the condition, and it does so
/// without any immediate symptom: a threshold too strict stores without
/// complaint and surfaces as <c>NO_FEASIBLE_PLAN</c> the next morning, once
/// per affected user, with nothing linking the two events. Measured on the
/// 318-dish catalogue, a 600 mg per-serving sodium limit left 2 of 60
/// <c>main</c> dishes and Step 4 could not assemble a meal at all.</para>
///
/// <para>So the rule is <b>tried before it is saved</b>, and the trial runs
/// inside the ML service. That is not a detour: F1 is three SQL clauses
/// reading <c>condition_rules</c>, and a C# version of them would be a
/// second implementation of the safety filter — the one nothing compares
/// against. <c>POST /condition-rules/preview</c> applies the rule in a
/// transaction it always rolls back, so the hypothetical is evaluated by
/// the real filter and no other session ever sees it.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin")]
[Authorize]
[AdminOnly]
public sealed class AdminConditionController(
    ListConditionRules list,
    SaveConditionRule save) : ApiController
{
    private string? CallerId => User.FindFirst("sub")?.Value;

    // ── §7.11.7 — read ────────────────────────────────────────────────

    /// <summary>
    /// <c>GET /admin/conditions</c> — every condition with its rules.
    /// </summary>
    [HttpGet("conditions")]
    public async Task<IActionResult> Conditions(CancellationToken ct = default)
        => Render(await list.HandleAsync(ct));

    // ── §7.11.8 — write, after a dry run ──────────────────────────────

    /// <summary>
    /// <c>PUT /admin/condition-rules/{id}</c> — save one rule, but only if
    /// the catalogue survives it.
    /// </summary>
    [HttpPut("condition-rules/{id}")]
    public async Task<IActionResult> PutRule(
        string id,
        AdminConditionRuleUpdateRequest req,
        CancellationToken ct = default)
        => Render(await save.HandleAsync(CallerId ?? "", id, req, ct));
}

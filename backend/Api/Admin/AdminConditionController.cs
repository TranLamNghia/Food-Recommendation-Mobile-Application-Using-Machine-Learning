using Api.Data;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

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
    AppDbContext db,
    IMlClient ml,
    ILogger<AdminConditionController> log) : ControllerBase
{
    private ObjectResult Fail(int status, string code, string message)
        => ApiProblem.Make(status, code, message, HttpContext.TraceIdentifier);

    private ObjectResult Invalid(string field, string message)
        => ApiProblem.Make(
            400, ErrorCode.ValidationFailed, "Dữ liệu gửi lên không hợp lệ",
            HttpContext.TraceIdentifier,
            [new ApiError.FieldError { Field = field, Message = message }]);

    private string? CallerId => User.FindFirst("sub")?.Value;

    // ── §7.11.7 — read ────────────────────────────────────────────────

    /// <summary>
    /// <c>GET /admin/conditions</c> — every condition with its rules.
    /// </summary>
    [HttpGet("conditions")]
    public async Task<IActionResult> Conditions(CancellationToken ct = default)
    {
        var conditions = await db.Conditions.AsNoTracking()
            .OrderBy(c => c.ConditionType)
            .ThenBy(c => c.NameVi)
            .ToListAsync(ct);

        // Counted in one grouped query rather than per condition: thirteen
        // conditions would otherwise be thirteen round trips, on a screen
        // that opens often.
        var affected = await db.UserConditions.AsNoTracking()
            .GroupBy(uc => uc.ConditionId)
            .Select(g => new { ConditionId = g.Key, Users = g.Count() })
            .ToDictionaryAsync(x => x.ConditionId, x => x.Users, ct);

        var rules = await
            (from r in db.ConditionRules.AsNoTracking()
             join t in db.Tags.AsNoTracking() on r.TagId equals t.Id into tt
             from t in tt.DefaultIfEmpty()
             select new { Rule = r, TagName = t == null ? null : t.NameVi })
            .ToListAsync(ct);

        var byCondition = rules
            .GroupBy(x => x.Rule.ConditionId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(x => x.Rule.RuleType)
                      .ThenBy(x => x.Rule.Nutrient)
                      .ThenBy(x => x.Rule.Id)
                      .Select(x => Row(x.Rule, x.TagName))
                      .ToList());

        return Ok(conditions.Select(c => new AdminConditionDto
        {
            Id = c.Id,
            Code = c.Code,
            NameVi = c.NameVi,
            ConditionType = c.ConditionType,
            Description = c.Description,
            AffectedUsers = affected.GetValueOrDefault(c.Id),
            Rules = byCondition.GetValueOrDefault(c.Id) ?? [],
        }));
    }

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
    {
        var condition = await db.Conditions.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == req.ConditionId, ct);
        if (condition is null)
        {
            return Invalid("conditionId", "Bệnh lý không tồn tại");
        }

        var existing = await db.ConditionRules
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        // The dry run first, and the SAVE only after it comes back. The
        // other order — save, then check, then undo — leaves a window in
        // which a plan generated for an affected user fails.
        var preview = await ml.RulePreviewAsync(new MlRulePreviewRequest
        {
            ConditionId = req.ConditionId!.Value,
            // Sent so the preview measures the EDIT. Without it, tightening
            // a threshold is measured as the old rule and the new one
            // applying together, which reads far stricter than the edit is.
            RuleId = existing is null ? null : id,
            RuleType = req.RuleType!,
            TagId = req.TagId,
            Nutrient = req.Nutrient,
            Comparator = req.Comparator,
            Threshold = req.Threshold,
            Scope = req.Scope!,
            SeverityMin = req.SeverityMin!,
            IsHard = req.IsHard!.Value,
            Penalty = req.Penalty,
            EvidenceLevel = req.EvidenceLevel!,
            Note = req.Note,
        }, ct);

        if (!preview.Ok)
        {
            // A 400 from the preview is the database's own CHECK speaking:
            // `chk_rule_shape`, `chk_rule_penalty` or `chk_rule_evidence`.
            // Passed through as 400, because §7.11.8 separates a malformed
            // rule from a workable one that is too strict — and the fix is
            // different for each.
            if (preview.Failure?.Status == 400)
            {
                // `Detail` is developer-facing — it carries the raw MySQL
                // text, constraint name and all — so it goes to the log and
                // not into `error.message`, which a person reads.
                log.LogWarning(
                    "Rule {Rule} on condition {Condition} was refused by a "
                    + "schema constraint: {Detail}",
                    id, req.ConditionId, preview.Failure.Detail);
                return Invalid(
                    "ruleType",
                    "Quy tắc không hợp lệ: sai bộ cột cho loại quy tắc này, "
                    + "thiếu mức phạt cho quy tắc mềm, hoặc mức bằng chứng "
                    + "không khớp loại quy tắc");
            }
            // Anything else and the rule does not get saved. Storing it
            // blind is the one option that is not available: an unmeasured
            // rule is exactly what this endpoint exists to prevent.
            return Fail(503, ErrorCode.MlUnavailable,
                        "Chưa thử được quy tắc trên danh mục, nên chưa lưu. "
                        + "Vui lòng thử lại sau.");
        }

        var impact = preview.Value!;
        if (impact.EmptyRequiredRoles.Count > 0)
        {
            log.LogWarning(
                "Admin {Admin} was refused rule {Rule} on condition {Condition}: "
                + "it empties {Roles}",
                CallerId, id, req.ConditionId,
                string.Join(", ", impact.EmptyRequiredRoles));

            return ApiProblem.Make(
                422, ErrorCode.RuleTooRestrictive,
                "Quy tắc này làm cạn vai trò món "
                + string.Join(", ", impact.EmptyRequiredRoles)
                + ", nên Bước 4 không dựng nổi thực đơn. Chưa lưu.",
                HttpContext.TraceIdentifier);
        }

        var plansToRegenerate = await PlansHoldingForbiddenDishAsync(
            req.ConditionId!.Value, ct);

        if (existing is null)
        {
            existing = new ConditionRules { Id = id };
            db.ConditionRules.Add(existing);
        }
        existing.ConditionId = req.ConditionId!.Value;
        existing.RuleType = req.RuleType!;
        existing.TagId = req.TagId;
        existing.Nutrient = req.Nutrient;
        existing.Comparator = req.Comparator;
        existing.Threshold = req.Threshold;
        existing.Scope = req.Scope!;
        existing.SeverityMin = req.SeverityMin!;
        existing.IsHard = req.IsHard!.Value;
        existing.Penalty = req.Penalty;
        existing.EvidenceLevel = req.EvidenceLevel!;
        existing.Note = req.Note;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exc)
        {
            // The preview already applied this exact row against the same
            // CHECKs, so reaching here means something changed in between.
            // Reported rather than swallowed: a 500 with a stack trace is
            // the answer that says least.
            log.LogError(exc, "Rule {Rule} passed the preview and then failed "
                              + "to save", id);
            return Invalid("ruleType",
                           "Quy tắc không lưu được theo ràng buộc của lược đồ");
        }

        log.LogInformation(
            "Admin {Admin} saved rule {Rule} on condition {Condition}; "
            + "{Foods} foods remain, {Users} users affected, {Plans} plans hold "
            + "a dish it now forbids",
            CallerId, id, req.ConditionId, impact.NFoods, impact.AffectedUsers,
            plansToRegenerate);

        var tagName = existing.TagId is null
            ? null
            : await db.Tags.AsNoTracking()
                .Where(t => t.Id == existing.TagId)
                .Select(t => t.NameVi)
                .FirstOrDefaultAsync(ct);

        return Ok(new AdminConditionRuleUpdateResponse
        {
            Rule = Row(existing, tagName),
            Impact = new AdminConditionRuleUpdateResponse.RuleImpact
            {
                FoodsRemaining = new Dictionary<string, int>(impact.ByRole),
                FoodsRemainingTotal = impact.NFoods,
                EmptyRequiredRoles = [.. impact.EmptyRequiredRoles],
                AffectedUsers = impact.AffectedUsers,
                PlansToRegenerate = plansToRegenerate,
            },
        });
    }

    // ── Shared ────────────────────────────────────────────────────────

    /// <summary>
    /// How many future plans belonging to users with this condition exist
    /// at all.
    ///
    /// <para>Counted for the days <b>from today on</b> only. A past day is
    /// a record of what somebody was offered and probably ate; rewriting it
    /// to satisfy a rule written afterwards would turn the diary into
    /// fiction, which is worse than a stale plan. §7.11.8 asks for the
    /// figure so a person can decide whether to rebuild — nothing is
    /// rebuilt automatically.</para>
    /// </summary>
    private async Task<int> PlansHoldingForbiddenDishAsync(
        uint conditionId, CancellationToken ct)
    {
        var today = Time.Clock.Today;
        return await db.MealPlans.AsNoTracking()
            .Where(p => p.PlanDate >= today)
            .Join(db.UserConditions.AsNoTracking(),
                  p => p.UserId, uc => uc.UserId, (p, uc) => new { p, uc })
            .Where(x => x.uc.ConditionId == conditionId)
            .Select(x => x.p.Id)
            .Distinct()
            .CountAsync(ct);
    }

    private static AdminConditionRuleDto Row(ConditionRules r, string? tagName)
        => new()
        {
            Id = r.Id,
            RuleType = r.RuleType,
            TagId = r.TagId,
            TagName = tagName,
            Nutrient = r.Nutrient,
            Comparator = r.Comparator,
            Threshold = r.Threshold,
            Scope = r.Scope,
            IsHard = r.IsHard,
            Penalty = r.Penalty,
            SeverityMin = r.SeverityMin,
            EvidenceLevel = r.EvidenceLevel,
            Note = r.Note,
        };
}

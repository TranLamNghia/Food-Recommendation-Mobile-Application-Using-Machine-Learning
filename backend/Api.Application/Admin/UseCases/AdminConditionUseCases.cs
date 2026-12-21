using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Microsoft.Extensions.Logging;

namespace Api.Admin;

/// <summary>Every condition with its rules — specification §7.11.7.</summary>
public sealed class ListConditionRules(IAdminConditionRepository conditions)
{
    public async Task<UseCaseResult<List<AdminConditionDto>>> HandleAsync(
        CancellationToken ct)
        => await conditions.ConditionsAsync(ct);
}

/// <summary>
/// Save one rule, but only if the catalogue survives it — specification
/// §7.11.8.
/// </summary>
public sealed class SaveConditionRule(
    IAdminConditionRepository conditions,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<SaveConditionRule> log)
{
    public async Task<UseCaseResult<AdminConditionRuleUpdateResponse>>
        HandleAsync(
            string callerId, string id, AdminConditionRuleUpdateRequest req,
            CancellationToken ct)
    {
        if (!await conditions.ConditionExistsAsync(req.ConditionId!.Value, ct))
        {
            return UseCaseError.Invalid("conditionId", "Bệnh lý không tồn tại");
        }

        var existing = await conditions.FindRuleAsync(id, ct);

        // THE DRY RUN FIRST, and the save only after it comes back. The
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
                return UseCaseError.Invalid(
                    "ruleType",
                    "Quy tắc không hợp lệ: sai bộ cột cho loại quy tắc này, "
                    + "thiếu mức phạt cho quy tắc mềm, hoặc mức bằng chứng "
                    + "không khớp loại quy tắc");
            }
            // Anything else and the rule does not get saved. Storing it
            // blind is the one option that is not available: an unmeasured
            // rule is exactly what this endpoint exists to prevent.
            return new UseCaseError(
                503, ErrorCode.MlUnavailable,
                "Chưa thử được quy tắc trên danh mục, nên chưa lưu. "
                + "Vui lòng thử lại sau.");
        }

        var impact = preview.Value!;
        if (impact.EmptyRequiredRoles.Count > 0)
        {
            log.LogWarning(
                "Admin {Admin} was refused rule {Rule} on condition "
                + "{Condition}: it empties {Roles}",
                callerId, id, req.ConditionId,
                string.Join(", ", impact.EmptyRequiredRoles));

            return new UseCaseError(
                422, ErrorCode.RuleTooRestrictive,
                "Quy tắc này làm cạn vai trò món "
                + string.Join(", ", impact.EmptyRequiredRoles)
                + ", nên Bước 4 không dựng nổi thực đơn. Chưa lưu.");
        }

        var plansToRegenerate =
            await conditions.PlansHoldingForbiddenDishAsync(
                req.ConditionId!.Value, ct);

        if (existing is null)
        {
            existing = new ConditionRules { Id = id };
            conditions.AddRule(existing);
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
            await uow.SaveChangesAsync(ct);
        }
        catch (WriteConflictException exc)
        {
            // The preview already applied this exact row against the same
            // CHECKs, so reaching here means something changed in between.
            // Reported rather than swallowed: a 500 with a stack trace is
            // the honest answer to a state nobody predicted.
            log.LogError(
                exc,
                "Rule {Rule} passed the preview and was then refused by the "
                + "database.", id);
            throw;
        }

        log.LogInformation(
            "Admin {Admin} saved rule {Rule} on condition {Condition}: "
            + "{Foods} foods remain, {Users} users affected, {Plans} plans "
            + "hold a dish it now forbids",
            callerId, id, req.ConditionId, impact.NFoods,
            impact.AffectedUsers, plansToRegenerate);

        var tagName = existing.TagId is null
            ? null
            : await conditions.TagNameAsync(existing.TagId.Value, ct);

        return new AdminConditionRuleUpdateResponse
        {
            Rule = AdminConditionRow.Row(existing, tagName),
            Impact = new AdminConditionRuleUpdateResponse.RuleImpact
            {
                FoodsRemaining = new Dictionary<string, int>(impact.ByRole),
                FoodsRemainingTotal = impact.NFoods,
                EmptyRequiredRoles = [.. impact.EmptyRequiredRoles],
                AffectedUsers = impact.AffectedUsers,
                PlansToRegenerate = plansToRegenerate,
            },
        };
    }
}

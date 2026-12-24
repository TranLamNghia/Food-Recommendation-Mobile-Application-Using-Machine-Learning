using Api.Entities;

namespace Api.Admin;

/// <summary>One rule as §7.11.7 and §7.11.8 both send it.</summary>
public static class AdminConditionRow
{
    public static AdminConditionRuleDto Row(ConditionRules r, string? tagName)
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

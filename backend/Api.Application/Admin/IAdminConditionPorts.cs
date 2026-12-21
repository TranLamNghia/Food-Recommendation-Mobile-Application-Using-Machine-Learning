using Api.Entities;

namespace Api.Admin;

/// <summary>The condition rule table, for an administrator — §7.11.7, §7.11.8.</summary>
public interface IAdminConditionRepository
{
    /// <summary>Every condition with its rules and how many people declared it.</summary>
    Task<List<AdminConditionDto>> ConditionsAsync(CancellationToken ct);

    /// <summary>Does this condition exist?</summary>
    Task<bool> ConditionExistsAsync(uint conditionId, CancellationToken ct);

    /// <summary>One rule by id, tracked, or <c>null</c>.</summary>
    Task<ConditionRules?> FindRuleAsync(string id, CancellationToken ct);

    void AddRule(ConditionRules rule);

    /// <summary>A tag's Vietnamese name, for the response.</summary>
    Task<string?> TagNameAsync(uint tagId, CancellationToken ct);

    /// <summary>
    /// How many plans from today onwards belong to someone who has declared
    /// this condition.
    ///
    /// <para>Counted, not rebuilt. §7.11.8 asks for the figure so a person
    /// can decide whether to regenerate — nothing is rebuilt
    /// automatically.</para>
    /// </summary>
    Task<int> PlansHoldingForbiddenDishAsync(
        uint conditionId, CancellationToken ct);
}

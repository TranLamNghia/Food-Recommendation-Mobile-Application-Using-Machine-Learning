using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <inheritdoc cref="IAdminConditionRepository"/>
public sealed class AdminConditionRepository(AppDbContext db)
    : IAdminConditionRepository
{
    public async Task<List<AdminConditionDto>> ConditionsAsync(
        CancellationToken ct)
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
                      .Select(x => AdminConditionRow.Row(x.Rule, x.TagName))
                      .ToList());

        return conditions.Select(c => new AdminConditionDto
        {
            Id = c.Id,
            Code = c.Code,
            NameVi = c.NameVi,
            ConditionType = c.ConditionType,
            Description = c.Description,
            AffectedUsers = affected.GetValueOrDefault(c.Id),
            Rules = byCondition.GetValueOrDefault(c.Id) ?? [],
        }).ToList();
    }

    public Task<bool> ConditionExistsAsync(uint conditionId, CancellationToken ct)
        => db.Conditions.AsNoTracking().AnyAsync(c => c.Id == conditionId, ct);

    public Task<ConditionRules?> FindRuleAsync(string id, CancellationToken ct)
        => db.ConditionRules.FirstOrDefaultAsync(r => r.Id == id, ct);

    public void AddRule(ConditionRules rule) => db.ConditionRules.Add(rule);

    public Task<string?> TagNameAsync(uint tagId, CancellationToken ct)
        => db.Tags.AsNoTracking()
            .Where(t => t.Id == tagId)
            .Select(t => t.NameVi)
            .FirstOrDefaultAsync(ct);

    public async Task<int> PlansHoldingForbiddenDishAsync(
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
}

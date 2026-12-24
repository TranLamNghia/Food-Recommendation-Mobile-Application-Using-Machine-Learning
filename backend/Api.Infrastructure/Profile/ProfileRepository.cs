using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Profile;

/// <inheritdoc cref="IProfileRepository"/>
public sealed class ProfileRepository(AppDbContext db) : IProfileRepository
{
    public Task<HealthProfiles?> FindAsync(string uid, CancellationToken ct)
        => db.HealthProfiles.FirstOrDefaultAsync(h => h.UserId == uid, ct);

    public void Add(HealthProfiles profile) => db.HealthProfiles.Add(profile);

    public async Task<List<uint>> ExistingConditionIdsAsync(
        IReadOnlyCollection<uint> ids, CancellationToken ct)
        => await db.Conditions
            .Where(c => ids.Contains(c.Id))
            .Select(c => c.Id)
            .ToListAsync(ct);

    public Task DeleteDeclaredConditionsAsync(string uid, CancellationToken ct)
        => db.UserConditions.Where(x => x.UserId == uid)
            .ExecuteDeleteAsync(ct);

    public void AddCondition(UserConditions row) => db.UserConditions.Add(row);

    public Task<List<UserConditionDto>> ReadConditionsAsync(
        string uid, CancellationToken ct)
        => db.UserConditions
            .Where(uc => uc.UserId == uid)
            .Join(db.Conditions, uc => uc.ConditionId, c => c.Id,
                  (uc, c) => new UserConditionDto
                  {
                      ConditionId = c.Id,
                      Code = c.Code,
                      NameVi = c.NameVi,
                      ConditionType = c.ConditionType,
                      Severity = uc.Severity,
                      Note = uc.Note,
                  })
            .OrderBy(x => x.ConditionId)
            .ToListAsync(ct);
}

/// <inheritdoc cref="IWeightLogRepository"/>
public sealed class WeightLogRepository(AppDbContext db) : IWeightLogRepository
{
    public Task<BodyLogs?> FindAsync(
        string uid, DateOnly day, CancellationToken ct)
        => db.BodyLogs.FirstOrDefaultAsync(
            b => b.UserId == uid && b.LoggedOn == day, ct);

    public void Add(BodyLogs row) => db.BodyLogs.Add(row);

    public Task<bool> HasWeighingAfterAsync(
        string uid, DateOnly day, CancellationToken ct)
        => db.BodyLogs.AnyAsync(b => b.UserId == uid && b.LoggedOn > day, ct);
}

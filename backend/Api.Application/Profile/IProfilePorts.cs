using Api.Entities;

namespace Api.Profile;

/// <summary>The health profile and the declared conditions — §7.2.</summary>
public interface IProfileRepository
{
    /// <summary>This user's profile row, tracked, or <c>null</c>.</summary>
    Task<HealthProfiles?> FindAsync(string uid, CancellationToken ct);

    void Add(HealthProfiles profile);

    /// <summary>Which of these condition ids exist.</summary>
    Task<List<uint>> ExistingConditionIdsAsync(
        IReadOnlyCollection<uint> ids, CancellationToken ct);

    /// <summary>
    /// Removes every condition this user has declared, <b>immediately</b> —
    /// this one does not wait for a save, because §7.2.5 replaces the list
    /// and the insert that follows would otherwise collide with the rows
    /// still there. The caller holds a transaction around both.
    /// </summary>
    Task DeleteDeclaredConditionsAsync(string uid, CancellationToken ct);

    void AddCondition(UserConditions row);

    /// <summary>The conditions this user has declared, for the response.</summary>
    Task<List<UserConditionDto>> ReadConditionsAsync(
        string uid, CancellationToken ct);
}

/// <summary><c>body_logs</c> — §7.10.1, and the profile form's weight.</summary>
public interface IWeightLogRepository
{
    Task<BodyLogs?> FindAsync(string uid, DateOnly day, CancellationToken ct);
    void Add(BodyLogs row);

    /// <summary>
    /// Is there a weighing after this day? If so the profile's current
    /// weight must not follow this one backwards.
    /// </summary>
    Task<bool> HasWeighingAfterAsync(
        string uid, DateOnly day, CancellationToken ct);
}

using Api.Entities;

namespace Api.Admin;

/// <summary>One account as §7.11.3 and §7.11.4 both send it.</summary>
public static class AdminUserRow
{
    // ── Shared ────────────────────────────────────────────────────────

    public static AdminUserListItemDto Row(
        Entities.Users user, Entities.UserPreferenceProfiles? profile)
        => new()
        {
            Id = user.Id,
            Email = user.Email,
            DisplayName = user.DisplayName,
            Role = user.Role,
            IsActive = user.IsActive,
            OnboardingCompletedAt = user.OnboardingCompletedAt,
            // Null rather than "cold" when there is no row: nothing has been
            // computed for this person yet, which is not the same as having
            // been computed and come out empty.
            Stage = profile?.Stage,
            NSignals = profile is null ? null : (int)profile.NSignals,
            CreatedAt = user.CreatedAt,
        };
}

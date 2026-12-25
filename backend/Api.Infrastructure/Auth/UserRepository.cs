using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Auth;

/// <inheritdoc cref="IUserRepository"/>
public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<Users?> FindByEmailAsync(string email, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

    public Task<Users?> FindAsync(string id, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);

    public Task<Users?> FindByGoogleAsync(string subject, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(u => u.GoogleSub == subject, ct);

    public Task<bool> EmailTakenAsync(string email, CancellationToken ct)
        => db.Users.AnyAsync(u => u.Email == email, ct);

    public void Add(Users user) => db.Users.Add(user);

    public async Task<MeResponse?> MeAsync(string userId, CancellationToken ct)
    {
        // ONE QUERY, not three. The two sub-selects become correlated
        // subqueries that MySQL answers in the same round trip.
        var found = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                User = u,
                HasProfile = db.HealthProfiles.Any(h => h.UserId == u.Id),
                Stage = db.UserPreferenceProfiles
                    .Where(p => p.UserId == u.Id)
                    .Select(p => p.Stage)
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(ct);

        return found is null ? null : new MeResponse
        {
            Id = found.User.Id,
            Email = found.User.Email,
            DisplayName = found.User.DisplayName,
            AvatarUrl = found.User.AvatarUrl,
            OnboardingCompletedAt = found.User.OnboardingCompletedAt,
            HasHealthProfile = found.HasProfile,
            // No `user_preference_profiles` row yet means no signal has been
            // given — which is precisely Stage 0, `cold`.
            PreferenceStage = string.IsNullOrEmpty(found.Stage)
                ? "cold"
                : found.Stage,
            Role = found.User.Role,
            CreatedAt = found.User.CreatedAt,
        };
    }
}

/// <inheritdoc cref="IAccountStatusReader"/>
public sealed class AccountStatusReader(AppDbContext db)
    : IAccountStatusReader
{
    public Task<bool?> IsActiveAsync(
        string userId, CancellationToken ct = default)
        => db.Users
            .Where(u => u.Id == userId)
            .Select(u => (bool?)u.IsActive)
            .FirstOrDefaultAsync(ct);
}

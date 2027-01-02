using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Admin;

/// <inheritdoc cref="IAdminUserRepository"/>
public sealed class AdminUserRepository(AppDbContext db) : IAdminUserRepository
{
    public async Task<AdminUserPageResponse> PageAsync(
        string? role, bool? isActive, string? stage, string? q,
        int page, int pageSize, CancellationToken ct)
    {
        // A LEFT join, because a user with no preference profile row is a
        // normal state — everybody is in it until their first swipe — and an
        // inner join would hide exactly the newest accounts.
        var rows =
            from u in db.Users.AsNoTracking()
            join p in db.UserPreferenceProfiles.AsNoTracking()
                on u.Id equals p.UserId into pp
            from p in pp.DefaultIfEmpty()
            select new { User = u, Profile = p };

        if (role is not null)
        {
            rows = rows.Where(x => x.User.Role == role);
        }
        if (isActive is not null)
        {
            rows = rows.Where(x => x.User.IsActive == isActive);
        }
        if (stage is not null)
        {
            rows = rows.Where(x => x.Profile != null && x.Profile.Stage == stage);
        }
        if (!string.IsNullOrWhiteSpace(q))
        {
            // Two people may share a display name, so both come back; the
            // email beside each is what tells them apart.
            var needle = q.Trim();
            rows = rows.Where(
                x => x.User.Email.Contains(needle)
                     || x.User.DisplayName.Contains(needle));
        }

        var total = await rows.CountAsync(ct);

        var slice = await rows
            // Newest first: the reason to open this screen is almost always
            // something that just happened. Id breaks the tie, so a page
            // boundary cannot drop an account created in the same second.
            .OrderByDescending(x => x.User.CreatedAt)
            .ThenBy(x => x.User.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new AdminUserPageResponse
        {
            Items = [.. slice.Select(x => AdminUserRow.Row(x.User, x.Profile))],
            Page = page,
            PageSize = pageSize,
            TotalItems = total,
            TotalPages = total == 0 ? 0 : (total + pageSize - 1) / pageSize,
        };
    }

    public Task<Users?> FindAsync(string id, CancellationToken ct)
        => db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);

    public Task<int> LiveSessionCountAsync(string id, CancellationToken ct)
        => db.RefreshTokens.CountAsync(
            t => t.UserId == id && t.RevokedAt == null, ct);

    public Task<UserPreferenceProfiles?> PreferenceProfileAsync(
        string id, CancellationToken ct)
        => db.UserPreferenceProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == id, ct);
}

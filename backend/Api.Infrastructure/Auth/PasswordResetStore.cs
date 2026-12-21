using Api.Data;
using Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Api.Auth;

/// <inheritdoc cref="IPasswordResetRepository"/>
public sealed class PasswordResetRepository(AppDbContext db)
    : IPasswordResetRepository
{
    public Task<int> CodesSinceAsync(
        string userId, DateTime since, CancellationToken ct)
        => db.PasswordResets.CountAsync(
            r => r.UserId == userId && r.CreatedAt > since, ct);

    public Task<PasswordResets?> FindByHashAsync(
        string tokenHash, CancellationToken ct)
        => db.PasswordResets
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, ct);

    public void Add(PasswordResets row) => db.PasswordResets.Add(row);

    public Task<int> ClaimAsync(string id, DateTime now, CancellationToken ct)
        => db.PasswordResets
            .Where(r => r.Id == id && r.UsedAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);

    public Task CloseAllAsync(
        string userId, DateTime now, CancellationToken ct)
        => db.PasswordResets
            .Where(r => r.UserId == userId && r.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);
}

/// <inheritdoc cref="IResetCodeChannel"/>
public sealed class ResetCodeChannel(ResetMailQueue mail) : IResetCodeChannel
{
    public (string Token, string Hash) NewCode()
    {
        var token = TokenService.NewRefreshToken();
        return (token, TokenService.Hash(token));
    }

    public string HashOf(string token) => TokenService.Hash(token.Trim());

    public bool TryEnqueue(
        string email, string displayName, string token, DateTime expiresAt)
        => mail.TryEnqueue(
            new ResetMail(email, displayName, token, expiresAt));
}

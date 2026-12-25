using Api.Entities;

namespace Api.Auth;

/// <summary>The token pair returned to the frontend.</summary>
public sealed record TokenPair(
    string AccessToken, string RefreshToken, int ExpiresInSeconds);

/// <summary>
/// The result of looking up a refreshToken the frontend sent in.
/// </summary>
public enum RefreshOutcome
{
    /// <summary>Valid and still alive — issue a new pair.</summary>
    Valid,

    /// <summary>Not in the database, or already expired.</summary>
    Unknown,

    /// <summary>
    /// Already revoked and sent in again — a leak signal. The whole family
    /// is revoked.
    /// </summary>
    Reused,
}

/// <summary>
/// Issuing, rotating and revoking sessions — specification §2.4.
/// </summary>
///
/// <remarks>
/// <para>A port because the implementation signs JWTs and hashes refresh
/// tokens into a table: both are infrastructure. What a use case needs to
/// say is "this person is in" or "cut this chain", and nothing about
/// HMAC.</para>
/// </remarks>
public interface ITokenIssuer
{
    Task<TokenPair> IssueAsync(Users user, bool onboarded);

    /// <summary>
    /// Exchanges one refresh token for a new pair, claiming the old row.
    /// <c>null</c> means the race was lost — another request claimed it
    /// first, which is indistinguishable from a leak.
    /// </summary>
    Task<TokenPair?> RotateAsync(Users user, bool onboarded, string oldId);

    /// <summary>Looks up a refreshToken without changing anything.</summary>
    Task<(RefreshOutcome Outcome, RefreshTokens? Row)> InspectAsync(
        string refreshToken);

    /// <summary>Revokes a token and everything it was rotated into.</summary>
    Task RevokeFamilyAsync(string startId);

    /// <summary>Ends every session of one account.</summary>
    Task RevokeAllAsync(string userId);
}

/// <summary>
/// Hashing and checking a password.
/// </summary>
///
/// <remarks>
/// <para>A port so the application layer never names BCrypt. The cost
/// factor, and the fact that verification is deliberately slow, belong to
/// the implementation — but one property is relied on HERE and is part of
/// the contract: <see cref="Verify"/> takes the same time whether or not
/// the hash belongs to a real account, so §7.1.2 can hide which emails are
/// registered.</para>
/// </remarks>
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);

    /// <summary>
    /// A hash of a password nobody knows, to verify against when the email
    /// does not exist — so the answer takes as long either way.
    /// </summary>
    string DummyHash { get; }
}

/// <summary>What came of checking a Google ID token.</summary>
public enum GoogleOutcome
{
    Valid,

    /// <summary>Forged, expired, or issued to a different app.</summary>
    Invalid,

    /// <summary>
    /// It could not be checked: not configured, or Google was unreachable.
    /// </summary>
    Unavailable,
}

/// <summary>The person a Google ID token speaks for.</summary>
public sealed record GoogleAccount(
    string Subject, string Email, bool EmailVerified,
    string? Name, string? Picture);

/// <summary>Checks a Google ID token — specification §7.1.8.</summary>
public interface IGoogleIdentity
{
    Task<(GoogleOutcome Outcome, GoogleAccount? Account)> VerifyAsync(
        string idToken, CancellationToken ct);
}

/// <summary>Accounts — specification §7.1.</summary>
public interface IUserRepository
{
    Task<Users?> FindByEmailAsync(string email, CancellationToken ct);
    Task<Users?> FindAsync(string id, CancellationToken ct);

    /// <summary>The account created by this Google <c>sub</c>.</summary>
    Task<Users?> FindByGoogleAsync(string subject, CancellationToken ct);
    Task<bool> EmailTakenAsync(string email, CancellationToken ct);
    void Add(Users user);

    /// <summary>
    /// Everything <c>GET /auth/me</c> answers with, in ONE query.
    ///
    /// <para>Three round trips for an endpoint the frontend calls the moment
    /// the app opens is three internal network hops before the first screen
    /// can be drawn.</para>
    /// </summary>
    Task<MeResponse?> MeAsync(string userId, CancellationToken ct);
}

/// <summary>Reset codes — specification §7.1.5 and §7.1.6.</summary>
public interface IPasswordResetRepository
{
    /// <summary>How many codes this account was issued since an instant.</summary>
    Task<int> CodesSinceAsync(string userId, DateTime since, CancellationToken ct);

    /// <summary>The row a code hashes to, read-only, or <c>null</c>.</summary>
    Task<PasswordResets?> FindByHashAsync(string tokenHash, CancellationToken ct);

    void Add(PasswordResets row);

    /// <summary>
    /// Claims one code with a conditional UPDATE, <b>immediately</b> —
    /// returns how many rows it touched.
    ///
    /// <para>Two requests carrying the same code both pass the read before
    /// this, and only the one whose UPDATE touches a row may go on. Without
    /// it a leaked code could be used twice inside the same millisecond, and
    /// "usable exactly once" would be a hope. It does not wait for a save;
    /// the caller holds a transaction around it.</para>
    /// </summary>
    Task<int> ClaimAsync(
        string id, DateTime now, CancellationToken ct);

    /// <summary>
    /// Marks every live code of this account used, <b>immediately</b>.
    ///
    /// <para>Not in the specification. A user who asked for a code twice and
    /// used the second still has the first sitting in their inbox for up to
    /// 15 minutes. Marked used rather than deleted, so a later attempt with
    /// one is still recorded as such.</para>
    /// </summary>
    Task CloseAllAsync(string userId, DateTime now, CancellationToken ct);
}

/// <summary>
/// Making and hashing a reset code, and posting it.
/// </summary>
public interface IResetCodeChannel
{
    /// <summary>A fresh code, and the hash that is stored for it.</summary>
    (string Token, string Hash) NewCode();

    /// <summary>The stored hash of a code the user sent back.</summary>
    string HashOf(string token);

    /// <summary>
    /// Queues the mail. <c>false</c> when the queue is full — the code is
    /// still stored, and the caller logs that the mail was dropped.
    /// </summary>
    bool TryEnqueue(
        string email, string displayName, string token, DateTime expiresAt);
}

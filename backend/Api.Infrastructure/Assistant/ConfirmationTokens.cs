using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Api.Auth;
using Microsoft.IdentityModel.Tokens;

namespace Api.Assistant;

/// <inheritdoc cref="IConfirmationTokens"/>
///
/// <remarks>
/// <para><c>payload.signature</c>, both base64url, HMAC-SHA256 over the
/// payload as sent. Everything the confirmation will do is in the payload:
/// change the stars, the dish, the plan row or the user and the signature
/// no longer holds.</para>
///
/// <para>The key is <b>derived</b> from the JWT signing key rather than being
/// it. No new secret to deploy, and neither kind of token can pass for the
/// other.</para>
/// </remarks>
public sealed class ConfirmationTokens(JwtOptions jwt, TimeProvider time)
    : IConfirmationTokens
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>The one thing a confirmation token can authorise.</summary>
    private const string Action = "mark_eaten_and_rate";

    /// <summary>
    /// Marking a whole meal eaten, or taking that back. A separate action
    /// from <see cref="Action"/> so a token for one can never be replayed
    /// as the other: they write different tables.
    /// </summary>
    private const string MarkAction = "mark_meal";

    /// <summary>
    /// A clarification carries no authority at all — it only says what was
    /// being asked. It is a separate action so a half-finished question can
    /// never be replayed as an agreement to write something.
    /// </summary>
    private const string ContextAction = "pending_clarification";

    /// <summary>
    /// Longer than <see cref="Lifetime"/>: answering "món nào?" out loud
    /// takes a moment, and a question that expires while the user is still
    /// reading it sends them back to a model that has forgotten it.
    /// </summary>
    public static readonly TimeSpan ContextLifetime = TimeSpan.FromMinutes(10);

    private readonly byte[] _key = HKDF.DeriveKey(
        HashAlgorithmName.SHA256,
        Encoding.UTF8.GetBytes(jwt.SigningKey),
        outputLength: 32,
        info: "assistant-confirmation-v1"u8.ToArray());

    private sealed record Payload(
        string Action, long Exp, EatenRatingConfirmation What);

    private sealed record ContextPayload(
        string Action, long Exp, PendingClarification What);

    private sealed record MarkPayload(
        string Action, long Exp, MealMarkConfirmation What);

    public (string Token, DateTimeOffset ExpiresAt) Issue(
        EatenRatingConfirmation what)
    {
        // Whole seconds, so the time shown is the time enforced.
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            (time.GetUtcNow() + Lifetime).ToUnixTimeSeconds());
        var payload = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(
            new Payload(Action, expiresAt.ToUnixTimeSeconds(), what)));
        return ($"{payload}.{Base64UrlEncoder.Encode(Sign(payload))}", expiresAt);
    }

    public (EatenRatingConfirmation What, bool Expired)? Read(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }
        try
        {
            // Signature first: nothing unsigned is ever parsed as JSON.
            if (!CryptographicOperations.FixedTimeEquals(
                    Base64UrlEncoder.DecodeBytes(parts[1]), Sign(parts[0])))
            {
                return null;
            }
            var payload = JsonSerializer.Deserialize<Payload>(
                Base64UrlEncoder.DecodeBytes(parts[0]));
            return payload is not { Action: Action, What: { } what }
                ? null
                : (what, time.GetUtcNow().ToUnixTimeSeconds() >= payload.Exp);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    public (string Token, DateTimeOffset ExpiresAt) IssueContext(
        PendingClarification what)
    {
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            (time.GetUtcNow() + ContextLifetime).ToUnixTimeSeconds());
        var payload = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(
            new ContextPayload(
                ContextAction, expiresAt.ToUnixTimeSeconds(), what)));
        return ($"{payload}.{Base64UrlEncoder.Encode(Sign(payload))}", expiresAt);
    }

    public PendingClarification? ReadContext(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(
                    Base64UrlEncoder.DecodeBytes(parts[1]), Sign(parts[0])))
            {
                return null;
            }
            var payload = JsonSerializer.Deserialize<ContextPayload>(
                Base64UrlEncoder.DecodeBytes(parts[0]));
            return payload is not { Action: ContextAction, What: { } what }
                   || time.GetUtcNow().ToUnixTimeSeconds() >= payload.Exp
                ? null
                : what;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    public (string Token, DateTimeOffset ExpiresAt) IssueMark(
        MealMarkConfirmation what)
    {
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(
            (time.GetUtcNow() + Lifetime).ToUnixTimeSeconds());
        var payload = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(
            new MarkPayload(MarkAction, expiresAt.ToUnixTimeSeconds(), what)));
        return ($"{payload}.{Base64UrlEncoder.Encode(Sign(payload))}", expiresAt);
    }

    public (MealMarkConfirmation What, bool Expired)? ReadMark(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            return null;
        }
        try
        {
            // Signature first: nothing unsigned is ever parsed as JSON.
            if (!CryptographicOperations.FixedTimeEquals(
                    Base64UrlEncoder.DecodeBytes(parts[1]), Sign(parts[0])))
            {
                return null;
            }
            var payload = JsonSerializer.Deserialize<MarkPayload>(
                Base64UrlEncoder.DecodeBytes(parts[0]));
            return payload is not { Action: MarkAction, What: { } what }
                ? null
                : (what, time.GetUtcNow().ToUnixTimeSeconds() >= payload.Exp);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    private byte[] Sign(string payload)
        => HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(payload));
}

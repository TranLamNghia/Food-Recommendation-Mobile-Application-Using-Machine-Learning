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

    /// <summary>The one thing a token of this kind can authorise.</summary>
    private const string Action = "mark_eaten_and_rate";

    private readonly byte[] _key = HKDF.DeriveKey(
        HashAlgorithmName.SHA256,
        Encoding.UTF8.GetBytes(jwt.SigningKey),
        outputLength: 32,
        info: "assistant-confirmation-v1"u8.ToArray());

    private sealed record Payload(
        string Action, long Exp, EatenRatingConfirmation What);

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

    private byte[] Sign(string payload)
        => HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(payload));
}

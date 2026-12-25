using Google.Apis.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Api.Auth;

/// <summary>
/// Which Google client this server accepts tokens for: the <b>web</b> client
/// id, which the app names when it asks for a token. It is not a secret, and
/// the client secret is not used at all.
/// </summary>
public sealed record GoogleSignInOptions(string ClientId)
{
    public static GoogleSignInOptions FromConfiguration(IConfiguration config)
        => new((config["Auth:GoogleClientId"]
            ?? config["GOOGLE_CLIENT_OAUTH_WEB_CLIENT"]
            ?? string.Empty).Trim());
}

/// <inheritdoc cref="IGoogleIdentity"/>
public sealed class GoogleIdentity(
    GoogleSignInOptions options, ILogger<GoogleIdentity> log)
    : IGoogleIdentity
{
    public async Task<(GoogleOutcome, GoogleAccount?)> VerifyAsync(
        string idToken, CancellationToken ct)
    {
        // Without a client id there is no audience to check, and a token
        // issued to any other app would pass. So: refuse, never skip.
        if (options.ClientId.Length == 0)
        {
            log.LogError(
                "Google sign-in is off: GOOGLE_CLIENT_OAUTH_WEB_CLIENT is "
                + "not set.");
            return (GoogleOutcome.Unavailable, null);
        }

        try
        {
            // Checks the signature against Google's published keys, the
            // issuer, the expiry and the audience.
            var claims = await GoogleJsonWebSignature.ValidateAsync(
                idToken,
                new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = [options.ClientId],
                    // A server clock a little behind Google's would otherwise
                    // refuse a token for being issued in the future.
                    IssuedAtClockTolerance = TimeSpan.FromSeconds(30),
                }).WaitAsync(ct);

            return string.IsNullOrEmpty(claims.Subject)
                    || string.IsNullOrEmpty(claims.Email)
                ? (GoogleOutcome.Invalid, null)
                : (GoogleOutcome.Valid, new GoogleAccount(
                    claims.Subject, claims.Email, claims.EmailVerified,
                    claims.Name, claims.Picture));
        }
        catch (Exception ex) when (
            ex is InvalidJwtException
                // Not base64, or not JSON inside: the library lets the
                // parser's own exceptions through.
                or FormatException or Newtonsoft.Json.JsonException)
        {
            // The type only. The token is a credential, and a parser's
            // message can quote it.
            log.LogInformation(
                "Google token refused: {Reason}", ex.GetType().Name);
            return (GoogleOutcome.Invalid, null);
        }
        catch (Exception ex) when (
            ex is HttpRequestException
            || (ex is OperationCanceledException
                && !ct.IsCancellationRequested))
        {
            log.LogWarning(ex, "Google's signing keys could not be read.");
            return (GoogleOutcome.Unavailable, null);
        }
    }
}

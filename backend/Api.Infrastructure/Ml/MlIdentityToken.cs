using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace Api.Ml;

/// <summary>
/// The Google-signed identity token one Cloud Run service needs in order
/// to call another.
/// </summary>
///
/// <remarks>
/// <para>The ML service is deployed with <c>--no-allow-unauthenticated</c>,
/// which is not a detail: it reads the <c>users</c> table directly, so it
/// must not be reachable from the internet at all. Cloud Run enforces that
/// at its own gate, BEFORE the request reaches the application — which
/// means <c>X-Internal-Key</c> never gets a chance to be checked, because
/// the call is refused with a 403 the application never sees.</para>
///
/// <para>Both are kept. The Google token says "this caller is allowed to
/// invoke this service"; the internal key says "this caller is the
/// backend". Dropping either leaves one gate where there were two.</para>
///
/// <para>Off by default. On this machine there is no metadata server, the
/// ML service is a process on localhost, and asking for a token would add
/// a failed HTTP call to every request. <c>ML_USE_ID_TOKEN=true</c> turns
/// it on, and only the deployed backend sets it.</para>
/// </remarks>
public interface IMlIdentityToken
{
    /// <summary>
    /// A bearer token for <paramref name="audience"/>, or <c>null</c> when
    /// identity tokens are not in use.
    /// </summary>
    Task<string?> GetAsync(string audience, CancellationToken ct);
}

/// <summary>Used where identity tokens are off — returns nothing.</summary>
public sealed class NoIdentityToken : IMlIdentityToken
{
    public Task<string?> GetAsync(string audience, CancellationToken ct)
        => Task.FromResult<string?>(null);
}

/// <summary>
/// Reads the token from the platform's metadata server.
/// </summary>
///
/// <remarks>
/// <para>No credentials and no library: on Cloud Run, a plain HTTP call to
/// a link-local address returns a token signed for the audience asked
/// for. The address is not reachable from anywhere else, which is what
/// makes it safe to call without authenticating first.</para>
/// </remarks>
public sealed class MetadataIdentityToken(
    HttpClient http,
    ILogger<MetadataIdentityToken> log) : IMlIdentityToken
{
    private const string MetadataUrl =
        "http://metadata.google.internal/computeMetadata/v1/instance/"
        + "service-accounts/default/identity?audience=";

    /// <summary>
    /// Tokens last an hour. Re-asking a few minutes early costs one HTTP
    /// call and removes the race where a token expires mid-flight.
    /// </summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(50);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _fetchedAt = DateTimeOffset.MinValue;

    public async Task<string?> GetAsync(string audience, CancellationToken ct)
    {
        if (_token is not null
            && DateTimeOffset.UtcNow - _fetchedAt < Lifetime)
        {
            return _token;
        }

        await _gate.WaitAsync(ct);
        try
        {
            // Checked again inside the gate: several requests can arrive
            // at an expired token together, and without this they would
            // each fetch a new one.
            if (_token is not null
                && DateTimeOffset.UtcNow - _fetchedAt < Lifetime)
            {
                return _token;
            }

            using var request = new HttpRequestMessage(
                HttpMethod.Get, MetadataUrl + Uri.EscapeDataString(audience));
            request.Headers.Add("Metadata-Flavor", "Google");

            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                // Reported, not thrown. The call that follows will be
                // refused by Cloud Run and reported as a 403 — which is
                // the honest outcome, and better than a 500 here that
                // hides which service said no.
                log.LogError(
                    "The metadata server refused an identity token for {Audience}: {Status}",
                    audience, (int)response.StatusCode);
                return null;
            }

            _token = (await response.Content.ReadAsStringAsync(ct)).Trim();
            _fetchedAt = DateTimeOffset.UtcNow;
            return _token;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            log.LogError(
                e, "Could not reach the metadata server for an identity token");
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Applying the token to a request.</summary>
public static class MlIdentityTokenExtensions
{
    public static async Task AuthenticateAsync(
        this IMlIdentityToken tokens,
        HttpRequestMessage request,
        string audience,
        CancellationToken ct)
    {
        var token = await tokens.GetAsync(audience, ct);
        if (token is not null)
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
        }
    }
}

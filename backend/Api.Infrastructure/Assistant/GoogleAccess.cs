using System.Net.Http.Headers;
using Google.Apis.Auth.OAuth2;

namespace Api.Assistant;

/// <summary>Puts Google credentials on an outgoing request.</summary>
public interface IGoogleAccess
{
    Task AuthorizeAsync(HttpRequestMessage request, CancellationToken ct);
}

/// <summary>
/// Application Default Credentials: the service account on Cloud Run, and
/// <c>gcloud auth application-default login</c> on a developer's machine.
/// No key file, and nothing to configure in either place.
/// </summary>
public sealed class ApplicationDefaultAccess : IGoogleAccess
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private GoogleCredential? _credential;

    public async Task AuthorizeAsync(
        HttpRequestMessage request, CancellationToken ct)
    {
        // The library caches and renews the token itself; what is kept here
        // is only the lookup of which credential to use. A failed lookup is
        // not kept, so logging in does not need a restart.
        if (_credential is null)
        {
            await _gate.WaitAsync(ct);
            try
            {
                _credential ??= (await GoogleCredential
                        .GetApplicationDefaultAsync(ct))
                    .CreateScoped(
                        "https://www.googleapis.com/auth/cloud-platform");
            }
            finally
            {
                _gate.Release();
            }
        }

        // With headers, not the bare token: a developer's own credential
        // also has to say which project's quota it is spending.
        var token = await ((ITokenAccessWithHeaders)_credential)
            .GetAccessTokenWithHeadersForRequestAsync(cancellationToken: ct);
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token.AccessToken);
        // Only the headers BESIDE the token. Despite the name this does not
        // set Authorization; relying on it sent every call unauthenticated.
        token.AddHeaders(request);
    }
}

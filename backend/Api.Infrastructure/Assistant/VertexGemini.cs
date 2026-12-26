using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Api.Assistant;

/// <summary>
/// One <c>generateContent</c> call to Gemini on Vertex AI, for the two
/// adapters that need one.
/// </summary>
///
/// <remarks>
/// <para>Plain REST and no SDK: it is one POST, and the ML service is
/// already called the same way.</para>
///
/// <para>One retry, and only for <c>429</c>: Vertex shares its capacity
/// between customers and refuses at once when it is short, even a project
/// sending a single request. It is spent inside the same time budget, so the
/// app is still waiting. Anything else is left to the client, which can send
/// the same <c>requestId</c> again safely.</para>
/// </remarks>
public sealed class VertexGemini(
    HttpClient http,
    AssistantOptions options,
    IGoogleAccess access,
    ILogger<VertexGemini> log)
{
    /// <summary>
    /// The first candidate, or <c>null</c> when there is no usable answer.
    /// Every reason is logged here.
    /// </summary>
    public async Task<JsonElement?> AskAsync(
        string model, JsonObject body, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            log.LogError(
                "The assistant is not configured: set AI_PROJECT, and "
                + "Assistant:Model or AI_MODEL.");
            return null;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(options.TimeoutMs);
        try
        {
            var first = await SendAsync(model, body, budget.Token);
            if (first.StatusCode == HttpStatusCode.TooManyRequests)
            {
                first.Dispose();
                await Task.Delay(RetryAfter, budget.Token);
                first = await SendAsync(model, body, budget.Token);
            }
            using var response = first;
            var answer = await response.Content.ReadAsStringAsync(budget.Token);
            if (!response.IsSuccessStatusCode)
            {
                log.LogError(
                    "Vertex AI answered {Status} for {Model}: {Body}",
                    (int)response.StatusCode, model,
                    answer.Length > 500 ? answer[..500] : answer);
                return null;
            }

            using var doc = JsonDocument.Parse(answer);
            if (!doc.RootElement.TryGetProperty("candidates", out var all)
                || all.GetArrayLength() == 0)
            {
                log.LogError(
                    "Vertex AI answered with no candidate ({Model}).", model);
                return null;
            }
            // Cloned: the document is disposed on return.
            return all[0].Clone();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogError(
                "Vertex AI did not answer within {Timeout} ms ({Model}).",
                options.TimeoutMs, model);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException
            or InvalidOperationException or Google.GoogleApiException
            or Google.Apis.Auth.OAuth2.Responses.TokenResponseException)
        {
            // `InvalidOperationException` is what a missing credential is.
            log.LogError(e, "Vertex AI could not be asked ({Model}).", model);
            return null;
        }
    }

    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1);

    private async Task<HttpResponseMessage> SendAsync(
        string model, JsonObject body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url(model))
        {
            Content = JsonContent.Create(body),
        };
        await access.AuthorizeAsync(request, ct);
        return await http.SendAsync(request, ct);
    }

    /// <summary>The parts of a candidate; none when it has no content.</summary>
    public static IEnumerable<JsonElement> Parts(JsonElement candidate)
        => candidate.TryGetProperty("content", out var content)
           && content.TryGetProperty("parts", out var parts)
            ? parts.EnumerateArray()
            : [];

    public static bool Finished(JsonElement candidate)
        => candidate.TryGetProperty("finishReason", out var reason)
           && reason.GetString() == "STOP";

    public static JsonArray Text(string text)
        => new(new JsonObject { ["text"] = text });

    private string Url(string model)
    {
        var host = options.Location == "global"
            ? "aiplatform.googleapis.com"
            : $"{options.Location}-aiplatform.googleapis.com";
        return $"https://{host}/v1/projects/{options.Project}/locations/"
            + $"{options.Location}/publishers/google/models/{model}"
            + ":generateContent";
    }
}

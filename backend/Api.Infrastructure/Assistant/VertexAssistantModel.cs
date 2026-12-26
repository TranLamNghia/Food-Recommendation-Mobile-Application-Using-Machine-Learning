using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Api.Assistant;

/// <summary><see cref="IAssistantModel"/> over Gemini on Vertex AI.</summary>
public sealed class VertexAssistantModel(
    VertexGemini gemini,
    AssistantOptions options,
    ILogger<VertexAssistantModel> log) : IAssistantModel
{
    public async Task<IReadOnlyList<AssistantCall>?> ChooseAsync(
        string userMessage, CancellationToken ct)
    {
        if (await gemini.AskAsync(options.Model, Body(userMessage), ct)
            is not { } candidate)
        {
            return null;
        }

        var calls = new List<AssistantCall>();
        foreach (var part in VertexGemini.Parts(candidate))
        {
            if (part.TryGetProperty("functionCall", out var call))
            {
                calls.Add(new AssistantCall(
                    call.GetProperty("name").GetString() ?? string.Empty,
                    call.TryGetProperty("args", out var args) ? args : default));
            }
        }

        // No call from a finished answer means "no function fits". No call
        // from one that was cut short or garbled means nothing, and telling
        // the user their request is unsupported would be wrong.
        if (calls.Count == 0 && !VertexGemini.Finished(candidate))
        {
            log.LogError("Vertex AI stopped early with no call ({Model}).",
                options.Model);
            return null;
        }
        return calls;
    }

    private static JsonObject Body(string userMessage) => new()
    {
        ["systemInstruction"] = new JsonObject
        {
            ["parts"] = VertexGemini.Text(AssistantPrompt.Instructions),
        },
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = VertexGemini.Text(userMessage),
        }),
        ["tools"] = new JsonArray(new JsonObject
        {
            ["functionDeclarations"] = JsonNode.Parse(AssistantPrompt.Functions),
        }),
        // Room for a model that thinks before it calls: its reasoning counts
        // against this, and running out yields no call at all.
        ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = 2048 },
    };
}

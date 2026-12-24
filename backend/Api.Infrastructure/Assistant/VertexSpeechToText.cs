using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Api.Assistant;

/// <summary><see cref="ISpeechToText"/> over Gemini on Vertex AI.</summary>
public sealed class VertexSpeechToText(
    VertexGemini gemini,
    AssistantOptions options,
    ILogger<VertexSpeechToText> log) : ISpeechToText
{
    public async Task<string?> TranscribeAsync(
        byte[] clip, string mimeType, CancellationToken ct)
    {
        if (await gemini.AskAsync(
                options.SpeechModel, Body(clip, mimeType), ct)
            is not { } candidate)
        {
            return null;
        }
        // Half a transcript is not one: it can read as another command.
        if (VertexGemini.Finished(candidate))
        {
            try
            {
                using var doc = JsonDocument.Parse(string.Concat(
                    VertexGemini.Parts(candidate).Select(p =>
                        p.TryGetProperty("text", out var t)
                            ? t.GetString() : null)));
                if (FunctionArguments.TryText(
                        doc.RootElement, "transcript", out var transcript))
                {
                    return transcript;
                }
            }
            catch (JsonException)
            {
                // Said below, with every other shape that is not a transcript.
            }
        }
        log.LogError("Vertex AI did not return a transcript ({Model}).",
            options.SpeechModel);
        return null;
    }

    /// <summary>
    /// An answer in a fixed shape, so that "no speech" is an empty string
    /// and not a sentence explaining that there was none.
    /// </summary>
    private static JsonObject Body(byte[] clip, string mimeType) => new()
    {
        ["systemInstruction"] = new JsonObject
        {
            ["parts"] = VertexGemini.Text(AssistantPrompt.Transcription),
        },
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(new JsonObject
            {
                ["inlineData"] = new JsonObject
                {
                    ["mimeType"] = mimeType,
                    ["data"] = Convert.ToBase64String(clip),
                },
            }),
        }),
        ["generationConfig"] = new JsonObject
        {
            ["maxOutputTokens"] = 2048,
            ["responseMimeType"] = "application/json",
            ["responseSchema"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["transcript"] = new JsonObject { ["type"] = "STRING" },
                },
                ["required"] = new JsonArray("transcript"),
            },
        },
    };
}

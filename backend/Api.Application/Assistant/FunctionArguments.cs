using System.Globalization;
using System.Text.Json;

namespace Api.Assistant;

/// <summary>
/// Reads arguments the model wrote. The declared schema is a request to the
/// model, not a guarantee from it, so every read says what it got instead of
/// assuming.
/// </summary>
public static class FunctionArguments
{
    /// <summary>The text, or <c>null</c> when absent, blank or not text.</summary>
    public static string? Text(JsonElement args, string name)
        => Find(args, name) is { ValueKind: JsonValueKind.String } v
           && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    /// <summary>As <see cref="Text"/>, but blank text is an answer too.</summary>
    public static bool TryText(JsonElement args, string name, out string text)
    {
        var found = Find(args, name) is { ValueKind: JsonValueKind.String } v
            ? v.GetString() : null;
        text = found ?? string.Empty;
        return found is not null;
    }

    public static IReadOnlyList<string> TextList(JsonElement args, string name)
        => Find(args, name) is { ValueKind: JsonValueKind.Array } v
            ? v.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .Distinct()
                .ToList()
            : [];

    public static double? Number(JsonElement args, string name)
        => Find(args, name) is { ValueKind: JsonValueKind.Number } v
           && v.TryGetDouble(out var number)
            ? number
            : null;

    /// <summary>
    /// <c>false</c> only when something was given and it is not a date — a
    /// missing one is fine and leaves <paramref name="date"/> null.
    /// </summary>
    public static bool TryDate(JsonElement args, string name, out DateOnly? date)
    {
        date = null;
        if (Text(args, name) is not { } text)
        {
            return true;
        }
        if (!DateOnly.TryParseExact(
                text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            return false;
        }
        date = parsed;
        return true;
    }

    private static JsonElement? Find(JsonElement args, string name)
        => args.ValueKind == JsonValueKind.Object
           && args.TryGetProperty(name, out var value)
            ? value
            : null;
}

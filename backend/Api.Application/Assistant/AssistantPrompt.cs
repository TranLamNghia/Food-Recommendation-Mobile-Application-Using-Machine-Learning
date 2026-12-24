using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Api.Assistant;

/// <summary>
/// What the model is told. The rules and the function declarations are
/// files under <c>Prompt/</c>, which <c>tools/smoke/poc_gemini_audio.py</c>
/// reads as well — so what was measured is what runs.
/// </summary>
public static class AssistantPrompt
{
    public static string Instructions { get; } = Read("instructions.txt");

    /// <summary>What the speech-to-text call is told.</summary>
    public static string Transcription { get; } = Read("transcription.txt");

    /// <summary>A JSON array of function declarations.</summary>
    public static string Functions { get; } = Read("functions.json");

    private static readonly CultureInfo Vietnamese = new("vi-VN");

    private static readonly JsonSerializerOptions Json = new()
    {
        // Readable Vietnamese instead of \u escapes: fewer tokens, and the
        // model compares these names with what the user typed. This goes
        // into a JSON request body, never into HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Today, the dishes that can be named, and the sentence. No profile,
    /// no conditions, no account details, and no database ids: the model
    /// does not need them to pick a function.
    /// </summary>
    public static string UserMessage(
        string text, DateTime now, IReadOnlyList<MealReference> meals)
    {
        var dishes = JsonSerializer.Serialize(
            meals.Select(m => new
            {
                @ref = m.Ref,
                name = m.FoodName,
                date = m.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                meal = m.MealType,
            }),
            Json);
        var weekday = now.ToString("dddd", Vietnamese);
        var stamp = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var clock = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        return $"Hôm nay: {stamp} ({weekday}), {clock}.\n"
            + $"Danh sách món: {dishes}\n"
            + $"Câu lệnh: {text}";
    }

    private static string Read(string file)
    {
        var assembly = typeof(AssistantPrompt).Assembly;
        using var stream = assembly.GetManifestResourceStream(
            $"Api.Assistant.Prompt.{file}")
            ?? throw new InvalidOperationException(
                $"Prompt/{file} is not embedded in {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

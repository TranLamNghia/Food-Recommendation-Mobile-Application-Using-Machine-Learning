using Microsoft.Extensions.Configuration;

namespace Api.Assistant;

/// <summary>
/// Which model answers, and where — the only place either is decided.
///
/// <para>The model's name is in <c>appsettings.json</c> under
/// <c>Assistant:Model</c>, or <c>AI_MODEL</c> in the environment. There is
/// no default in code: Google retires these models about a year after
/// release, and a name compiled in would be the one nobody remembers to
/// change.</para>
///
/// <para>Missing configuration does not stop the server, for the reason
/// <c>MlOptions</c> gives: this is a shortcut to screens that all work
/// without it. The endpoint answers <c>503 AI_UNAVAILABLE</c>.</para>
/// </summary>
public sealed class AssistantOptions
{
    public const string Section = "Assistant";

    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// The model that turns speech into text. Blank means <see cref="Model"/>;
    /// separate because the two jobs can be moved to different ones.
    /// </summary>
    public string TranscriptionModel { get; set; } = string.Empty;

    public string SpeechModel
        => string.IsNullOrWhiteSpace(TranscriptionModel)
            ? Model : TranscriptionModel;

    /// <summary>The Google Cloud project billed for the calls.</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>
    /// <c>global</c> unless configured otherwise. Neither model measured for
    /// this is served from <c>asia-southeast1</c>.
    /// </summary>
    public string Location { get; set; } = "global";

    /// <summary>
    /// Eight seconds for one model call. A voice command makes two, and the
    /// app waits longer for those (<c>AssistantApi.timeout</c>): an answer
    /// that arrives after the caller has gone is one the user is told
    /// failed.
    /// </summary>
    public int TimeoutMs { get; set; } = 8000;

    /// <summary>
    /// Commands one user may send to the model per window. <b>0 means no
    /// limit</b>, which is for development only: every command is billed.
    /// </summary>
    public int MaxCommands { get; set; }

    public int WindowMinutes { get; set; } = 60;

    public bool Enabled
        => !string.IsNullOrWhiteSpace(Model)
           && !string.IsNullOrWhiteSpace(Project);

    /// <summary>
    /// The environment wins here, unlike <c>MlOptions</c>, because the model
    /// name has a committed default to win over: changing the model on a
    /// running service must not need a rebuild.
    /// </summary>
    public static AssistantOptions FromConfiguration(IConfiguration configuration)
    {
        var o = new AssistantOptions();
        configuration.GetSection(Section).Bind(o);
        o.Model = Env("AI_MODEL") ?? o.Model.Trim();
        o.TranscriptionModel =
            Env("AI_TRANSCRIPTION_MODEL") ?? o.TranscriptionModel.Trim();
        o.Project = Env("AI_PROJECT") ?? o.Project.Trim();
        o.Location = Env("AI_LOCATION") ?? o.Location.Trim();
        if (int.TryParse(Env("AI_TIMEOUT_MS"), out var ms) && ms > 0)
        {
            o.TimeoutMs = ms;
        }
        if (int.TryParse(Env("AI_MAX_COMMANDS"), out var max) && max >= 0)
        {
            o.MaxCommands = max;
        }
        if (int.TryParse(Env("AI_WINDOW_MINUTES"), out var window) && window > 0)
        {
            o.WindowMinutes = window;
        }
        return o;
    }

    private static string? Env(string name)
        => Environment.GetEnvironmentVariable(name) is { } value
           && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
}

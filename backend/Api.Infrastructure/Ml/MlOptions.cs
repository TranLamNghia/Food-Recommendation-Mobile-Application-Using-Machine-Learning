using Microsoft.Extensions.Configuration;

namespace Api.Ml;

/// <summary>
/// Where the ML service is, and the shared secret that opens it —
/// specification §8.
///
/// <para>The key is read from the <c>ML_INTERNAL_KEY</c> environment
/// variable, the same name <c>ml/api.py</c> uses, and the same reason as
/// <c>JWT_SIGNING_KEY</c>: this repository is public, so a key in a
/// committed file lets anyone who can read the repo call a service that
/// reads the <c>users</c> table directly.</para>
///
/// <para><b>A missing key does not stop the server.</b> That is the one
/// deliberate difference from the JWT key, which throws at startup. The
/// backend has to keep producing a meal plan when the ML service is
/// unreachable — specification §8.1 calls it soft degradation — and "the key
/// was never configured" is just one more way for the service to be
/// unreachable. Crashing on it would turn an optional dependency into a
/// required one. Instead <see cref="Enabled"/> is <c>false</c>, every call
/// returns <see cref="MlFailureKind.Disabled"/>, and
/// <see cref="MlClient"/> logs that once at error level so it fails
/// LOUDLY in the log rather than silently in the scores.</para>
/// </summary>
public sealed class MlOptions
{
    public const string Section = "MlService";

    /// <summary>
    /// The root of the ML service. <c>tools/run/run_ml_service.py</c> binds
    /// <c>http://localhost:8000</c>.
    /// </summary>
    public string BaseUrl { get; set; } = "http://localhost:8000";

    /// <summary>
    /// The value sent as <c>X-Internal-Key</c>. Empty means "not
    /// configured" — see the note on the class.
    /// </summary>
    public string InternalKey { get; set; } = string.Empty;

    /// <summary>
    /// 5 000 ms. Specification §8.1 says two seconds in prose, and this is
    /// a deliberate departure from it — see <c>DOC_DEVIATIONS.md</c>.
    ///
    /// <para>Two seconds is right for a service already warm, which is the
    /// only kind this had while everything ran on one machine. On a hosting
    /// platform the service is allowed to sleep when idle, and waking it
    /// costs more than the whole budget: <c>load_active_model</c> in a cold
    /// process measures 3.2 s. The first person to ask for a meal plan
    /// after any quiet spell would be served a rule-based plan, and told
    /// nothing, because degrading silently is what the budget is FOR.</para>
    ///
    /// <para>Five seconds is affordable here because the screen that waits
    /// on this call says what it is doing — the app does not show a bare
    /// spinner while a plan is built. It is not affordable everywhere: the
    /// same budget covers calls made from screens with no such wait, and
    /// those now degrade more slowly than they did. That trade is recorded
    /// rather than hidden.</para>
    ///
    /// <para>The budget covers the WHOLE call, connect to last byte, and
    /// there is still no retry. A retry would make the worst case 10 s, and
    /// §8.1's answer to a slow service is to stop asking, not ask again.
    /// </para>
    /// </summary>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Whether the ML service can be called at all. A separate flag from
    /// "the call failed", because a missing key is a deployment fault that
    /// no amount of retrying will fix.
    /// </summary>
    public bool Enabled => !string.IsNullOrWhiteSpace(InternalKey);

    /// <summary>
    /// Reads the environment, config second. Mirrors how
    /// <c>Program.cs</c> resolves the JWT key and the connection string.
    /// </summary>
    /// <summary>
    /// <see cref="BaseUrl"/> without its trailing slash — the audience a
    /// Google-signed identity token has to carry.
    ///
    /// <para>Not the same string, and the difference is one character.
    /// <c>BaseUrl</c> ends in a slash on purpose, so that
    /// <c>new Uri(base, "predict")</c> keeps the last path segment. An
    /// audience must NOT: Cloud Run compares it to the service URL
    /// exactly, so a token minted for <c>https://x.run.app/</c> is refused
    /// at a service published as <c>https://x.run.app</c>.</para>
    ///
    /// <para>What that refusal looks like is the reason this has its own
    /// property and its own test: a 403 from the PLATFORM, before the
    /// request reaches the application. The ML service logs nothing,
    /// because nothing arrived — so the evidence points at a service that
    /// is working fine.</para>
    /// </summary>
    public string Audience => BaseUrl.TrimEnd('/');

    public static MlOptions FromConfiguration(IConfiguration configuration)
    {
        var o = new MlOptions();
        configuration.GetSection(Section).Bind(o);

        // Configuration first, environment as the fallback — the same order
        // `Program.cs` resolves `Jwt:SigningKey` and the connection string
        // in. Reversing it for one setting would mean `appsettings` wins
        // here and loses there, which is the kind of difference nobody
        // remembers at three in the morning.
        var url = configuration[$"{Section}:BaseUrl"];
        if (string.IsNullOrWhiteSpace(url))
        {
            url = Environment.GetEnvironmentVariable("ML_SERVICE_URL");
        }
        if (!string.IsNullOrWhiteSpace(url))
        {
            o.BaseUrl = url.Trim();
        }

        var key = configuration[$"{Section}:InternalKey"];
        if (string.IsNullOrWhiteSpace(key))
        {
            // Where the key actually lives: `.env`, never a committed file.
            key = Environment.GetEnvironmentVariable("ML_INTERNAL_KEY");
        }
        o.InternalKey = (key ?? string.Empty).Trim();

        // The budget is readable from the environment because it has to be
        // MEASURED where it runs, not where it was written. A platform's
        // cold start is its own number, and finding it should not mean
        // rebuilding and redeploying the backend to try a value.
        var budget = configuration[$"{Section}:TimeoutMs"];
        if (string.IsNullOrWhiteSpace(budget))
        {
            budget = Environment.GetEnvironmentVariable("ML_TIMEOUT_MS");
        }
        if (int.TryParse(budget, out var ms) && ms > 0)
        {
            o.TimeoutMs = ms;
        }

        if (!o.BaseUrl.EndsWith('/'))
        {
            // `new Uri(base, "predict")` DROPS the last path segment of the
            // base when it does not end in a slash: a base of
            // `http://h/ml` would resolve to `http://h/predict`. Normalised
            // once here rather than relying on every call site to remember.
            o.BaseUrl += "/";
        }
        return o;
    }
}

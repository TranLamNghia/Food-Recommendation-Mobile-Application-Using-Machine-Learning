using System.Text.Json;
using Api.Http;

namespace Api.Tests;

/// <summary>
/// The answer a deploy gate reads.
/// </summary>
///
/// <remarks>
/// Worth its own file because of what rides on it. `cloudbuild.yaml`
/// deploys a revision with `--no-traffic`, asks it this question, and only
/// then sends traffic. A false "ok" does not fail loudly — it hands 100% of
/// traffic to a revision that cannot serve, and the gate reports success
/// while doing it.
/// </remarks>
public class HealthTests
{
    private static Task Fine(CancellationToken ct) => Task.CompletedTask;

    [Fact]
    public async Task A_working_database_answers_200()
    {
        var got = await Health.AskAsync(Fine, default);

        Assert.True(got.IsUp);
        Assert.Equal(200, got.StatusCode);
        Assert.Null(got.Failure);
    }

    /// <summary>
    /// 503 and not 500: the difference is whether a caller should try
    /// again elsewhere or treat the request as broken.
    /// </summary>
    [Fact]
    public async Task An_unreachable_database_answers_503()
    {
        var got = await Health.AskAsync(
            _ => throw new TimeoutException(
                "Connect Timeout expired."),
            default);

        Assert.False(got.IsUp);
        Assert.Equal(503, got.StatusCode);
        Assert.NotNull(got.Failure);
    }

    /// <summary>
    /// The endpoint takes no token, so its body is public. A connection
    /// error names the host, the user and the port it tried — none of which
    /// belongs in an answer anybody can ask for.
    /// </summary>
    [Fact]
    public async Task The_body_keeps_the_failure_to_itself()
    {
        const string secret = "Access denied for datn_app@35.198.214.125";

        var got = await Health.AskAsync(
            _ => throw new InvalidOperationException(secret), default);
        var body = JsonSerializer.Serialize(got.Body);

        Assert.DoesNotContain("datn_app", body);
        Assert.DoesNotContain("35.198", body);
        Assert.DoesNotContain(secret, body);
        Assert.Equal(secret, got.Failure!.Message);
    }

    /// <summary>
    /// A probe that hangs must not hang the gate: cancellation travels
    /// through, and a cancelled probe is a failure like any other — the
    /// revision did not answer in time, so it does not get traffic.
    /// </summary>
    [Fact]
    public async Task A_probe_that_is_cancelled_is_not_healthy()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var got = await Health.AskAsync(
            ct => Task.Delay(Timeout.Infinite, ct), cancelled.Token);

        Assert.False(got.IsUp);
        Assert.Equal(503, got.StatusCode);
    }
}

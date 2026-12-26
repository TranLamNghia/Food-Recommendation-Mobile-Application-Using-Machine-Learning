namespace Api.Http;

/// <summary>
/// What <c>GET /health</c> answers, and why.
/// </summary>
///
/// <remarks>
/// <para>Pulled out of <c>Program.cs</c> so it can be tested. A top-level
/// statement is unreachable from the suite, and this one guards a deploy:
/// `cloudbuild.yaml` asks a freshly built revision this question and only
/// sends traffic to it on a 200. Answer 200 while the database is
/// unreachable and the gate waves through exactly what it exists to
/// stop.</para>
///
/// <para>The answer carries no detail about a failure. Whoever calls this
/// is on the public internet — the endpoint takes no token, because the
/// caller is deploy machinery rather than a person — and the shape of a
/// database error names hosts, users and sometimes columns. The detail
/// goes to the log, which only an operator reads.</para>
/// </remarks>
public static class Health
{
    public const string Path = "/health";

    /// <summary>
    /// Runs <paramref name="probe"/> and reports what happened. The probe
    /// is whatever proves the service can do its work — a real query, not
    /// a ping: a revision that cannot reach Cloud SQL still serves its own
    /// routes, so only touching the database tells the two apart.
    /// </summary>
    public static async Task<HealthAnswer> AskAsync(
        Func<CancellationToken, Task> probe, CancellationToken ct)
    {
        try
        {
            await probe(ct);
            return HealthAnswer.Up;
        }
        catch (Exception e)
        {
            return HealthAnswer.Down(e);
        }
    }
}

/// <summary>One answer: the code to send, the body, and what to log.</summary>
public sealed record HealthAnswer(
    int StatusCode, object Body, Exception? Failure)
{
    public static readonly HealthAnswer Up = new(
        200, new { status = "ok", database = "ok" }, null);

    /// <summary>
    /// 503, not 500: the service is there and the dependency it needs is
    /// not, which is what a load balancer and a deploy gate both read as
    /// "do not send traffic here yet".
    /// </summary>
    public static HealthAnswer Down(Exception failure) => new(
        503, new { status = "degraded", database = "unreachable" }, failure);

    public bool IsUp => StatusCode == 200;
}

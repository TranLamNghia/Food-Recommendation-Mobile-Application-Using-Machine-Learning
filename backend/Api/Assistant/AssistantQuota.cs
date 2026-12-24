using System.Threading.RateLimiting;

namespace Api.Assistant;

/// <summary>
/// <see cref="IAssistantQuota"/> as a fixed window per user. With
/// <c>Assistant:MaxCommands</c> at 0, which is what is committed, there is no
/// limit at all.
/// </summary>
///
/// <remarks>
/// <b>Counted in this process's memory.</b> Two Cloud Run instances count
/// separately and a restart starts again from zero, so the real ceiling is
/// the number times the instances. Decide before deploying whether that is
/// close enough; if not, this class is the only one to replace.
/// </remarks>
public sealed class AssistantQuota(AssistantOptions options)
    : IAssistantQuota, IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter =
        PartitionedRateLimiter.Create<string, string>(uid =>
            options.MaxCommands <= 0
                ? RateLimitPartition.GetNoLimiter(uid)
                : RateLimitPartition.GetFixedWindowLimiter(
                    uid,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = options.MaxCommands,
                        Window = TimeSpan.FromMinutes(options.WindowMinutes),
                        QueueLimit = 0,
                    }));

    public bool TryTake(string uid)
    {
        using var lease = _limiter.AttemptAcquire(uid);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

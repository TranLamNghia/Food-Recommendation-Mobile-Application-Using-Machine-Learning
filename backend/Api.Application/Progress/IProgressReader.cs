namespace Api.Progress;

/// <summary>
/// The day-by-day facts behind §7.9.1, gathered in one pass.
/// </summary>
/// <param name="Days">
/// What happened on each day that has either a plan or a diary line.
/// </param>
/// <param name="Weights">Every weighing in the range, oldest first.</param>
/// <param name="Feedbacks">How many ratings were sent in the range.</param>
public sealed record ProgressFacts(
    Dictionary<DateOnly, DayFacts> Days,
    List<WeightPointDto> Weights,
    int Feedbacks);

/// <summary>The read side of §7.9.1.</summary>
///
/// <remarks>
/// <para>One call, not five, because the five queries behind it are joined
/// in memory afterwards and splitting them across the port would move that
/// joining into the use case — where it would have to know which row came
/// from which table.</para>
/// </remarks>
public interface IProgressReader
{
    /// <param name="last">
    /// The last day that has happened: <paramref name="end"/> or today,
    /// whichever is earlier. A plan already built for tomorrow must not
    /// count as a day of zero compliance.
    /// </param>
    Task<ProgressFacts> GatherAsync(
        string uid, DateOnly start, DateOnly last, DateOnly end,
        CancellationToken ct);
}

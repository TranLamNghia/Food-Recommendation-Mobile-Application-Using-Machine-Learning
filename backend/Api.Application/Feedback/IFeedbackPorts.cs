using Api.Entities;

namespace Api.Feedback;

/// <summary>
/// The two questions §7.8.1 asks before accepting a rating, and the page
/// §7.8.2 answers with.
/// </summary>
public interface IFeedbackReader
{
    /// <summary>The dish's id and name, or <c>null</c> if there is no such dish.</summary>
    Task<(string Id, string Name)?> FoodBriefAsync(
        string foodId, CancellationToken ct);

    /// <summary>
    /// Was this dish ever put in one of this user's plans?
    ///
    /// <para>Any status counts, <c>replaced</c> and <c>skipped</c> included:
    /// the system did put it in front of them, and
    /// <see cref="WasEatenAsync"/> is what decides whether they went on to
    /// eat it.</para>
    /// </summary>
    Task<bool> WasSuggestedAsync(string uid, string foodId, CancellationToken ct);

    /// <summary>
    /// Did this user ever write it into the diary? Any day — a rating is an
    /// opinion about the dish, not about one sitting.
    /// </summary>
    Task<bool> WasEatenAsync(string uid, string foodId, CancellationToken ct);

    /// <summary>One page of this user's ratings, newest first.</summary>
    Task<FeedbackPageResponse> MineAsync(
        string uid, string? foodId, int page, int pageSize, CancellationToken ct);

    /// <summary>One of this user's own ratings by id, or <c>null</c>.</summary>
    Task<Feedbacks?> FindMineAsync(string uid, string id, CancellationToken ct);
}

/// <summary>The write side of §7.8.1.</summary>
public interface IFeedbackRepository
{
    void Add(Feedbacks entry);
}

using Api.Catalogue;
using Api.Entities;

namespace Api.Onboarding;

/// <summary>The taste survey's reads — specification §7.4.2 and §7.4.3.</summary>
public interface ISurveyReader
{
    /// <summary>When this account finished onboarding, or <c>null</c>.</summary>
    Task<DateTime?> OnboardingCompletedAtAsync(
        string uid, CancellationToken ct);

    /// <summary>Has this account declared a health profile?</summary>
    Task<bool> HasProfileAsync(string uid, CancellationToken ct);

    /// <summary>
    /// Which of these dishes this user can actually see — active, and either
    /// shared or their own.
    /// </summary>
    Task<List<string>> VisibleFoodIdsAsync(
        IReadOnlyCollection<string> ids, string uid, CancellationToken ct);

    /// <summary>The cards for a deck, by food id.</summary>
    Task<Dictionary<string, FoodCard>> CardsAsync(
        IReadOnlyCollection<string> ids, CancellationToken ct);

    /// <summary>
    /// The three taste axes of this session's swipes, against the shared
    /// catalogue's own averages.
    ///
    /// <para>Both sides go through the same arithmetic, so the user's
    /// average and the reference it is compared against are measured the
    /// same way. Two expressions for "sodium per gram" is how a comparison
    /// ends up measuring the difference between two formulas.</para>
    /// </summary>
    Task<TasteSummaryDto> TasteSummaryAsync(
        string uid, List<SurveySwipeDto> swipes, CancellationToken ct);
}

/// <summary>The taste survey's writes — specification §7.4.2.</summary>
public interface ISurveyRepository
{
    /// <summary>
    /// Clears this session's swipes, <b>immediately</b>.
    ///
    /// <para>Makes a retry of the same session idempotent. Without it, a
    /// client that re-sends after the ML service timed out would store every
    /// swipe twice and double that food's weight in the vector. It does not
    /// wait for a save; the caller holds a transaction around it.</para>
    /// </summary>
    Task ClearSessionAsync(
        string uid, string sessionId, CancellationToken ct);

    void Add(Interactions swipe);
}

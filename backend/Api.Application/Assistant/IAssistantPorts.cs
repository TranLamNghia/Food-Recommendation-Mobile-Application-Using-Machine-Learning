using System.Text.Json;

namespace Api.Assistant;

/// <summary>
/// The language model, reduced to the one thing it is used for: read a
/// sentence and name the function it asks for.
///
/// <para>It executes nothing and its prose is never shown. Which model is
/// behind it is configuration, and nothing in this layer knows its
/// name.</para>
/// </summary>
public interface IAssistantModel
{
    /// <summary>
    /// The calls the model asked for — none when no function fits — or
    /// <c>null</c> when it could not be asked. The reason is logged there.
    /// </summary>
    Task<IReadOnlyList<AssistantCall>?> ChooseAsync(
        string userMessage, CancellationToken ct);
}

/// <summary>Turns a recording into text, and does nothing with it.</summary>
public interface ISpeechToText
{
    /// <summary>
    /// The words spoken — empty when there are none — or <c>null</c> when
    /// the service could not be asked.
    /// </summary>
    Task<string?> TranscribeAsync(
        byte[] clip, string mimeType, CancellationToken ct);
}

/// <summary>
/// One function call as the model wrote it. <b>Untrusted</b>: a request to
/// be checked, never proof that the user authorised anything.
/// </summary>
public sealed record AssistantCall(string Name, JsonElement Args);

/// <summary>
/// "Yes, I ate that, and it gets this many stars" — everything the user
/// agrees to by confirming, and who they are.
/// </summary>
/// <param name="Date">
/// The day of the sitting being agreed to — the one the question named
/// out loud ("bạn đã ăn món này trong bữa sáng ngày 23/12 chưa?"), so the
/// answer that comes back can say which diary page the rating landed on.
///
/// <para>Optional, and last, so a token signed by an earlier build still
/// reads: a missing member comes back as <c>null</c>, which the client
/// already handles, rather than as 01/01/0001, which it would believe.</para>
/// </param>
public sealed record EatenRatingConfirmation(
    string UserId,
    string RequestId,
    string PlanItemId,
    string FoodId,
    int Rating,
    DateOnly? Date = null);

/// <summary>
/// "Yes, mark those dishes eaten" — or, with <see cref="Unmark"/>, "no, I
/// had not eaten them after all".
/// </summary>
/// <param name="ItemIds">
/// When marking: the plan rows to set to <c>eaten</c>. When unmarking: the
/// diary rows to delete — deleting one is what returns the planned dish to
/// <c>suggested</c>, because the status endpoint refuses to set that value
/// directly (<c>MealItemStatus.ClientSettable</c>).
///
/// <para>The ids are fixed when the question is asked, not when it is
/// answered. The plan can change in between, so each one is checked again
/// on the way through.</para>
/// </param>
/// <param name="Names">
/// The dish names the question read out, in order. Carried so the answer
/// can name exactly what it wrote even after the rows are gone — which,
/// when unmarking, they are.
/// </param>
public sealed record MealMarkConfirmation(
    string UserId,
    string RequestId,
    IReadOnlyList<string> ItemIds,
    IReadOnlyList<string> Names,
    DateOnly Date,
    bool Unmark);

/// <summary>
/// What the assistant was in the middle of asking about.
///
/// <para>Issued with every clarification, sent back with the next sentence,
/// and read WITHOUT the model. When the assistant asks "bạn muốn đánh giá
/// món nào?", the answer is one dish name — and a dish name on its own
/// carries no sign of being about a rating at all. Measured: the model read
/// it as <c>get_recent_meals</c> and answered that the dish had been eaten,
/// which is true and useless.</para>
///
/// <para>Signed rather than stored, for the same reason
/// <see cref="EatenRatingConfirmation"/> is: it survives a restart and any
/// instance can read it, with no table and no session.</para>
/// </summary>
/// <param name="FoodId">
/// The dish already settled on, when the question is only about the stars.
/// </param>
public sealed record PendingClarification(
    string UserId,
    string Intent,
    string? FoodId,
    string? FoodName);

/// <summary>
/// Signs what the user is being asked to confirm, and reads it back.
///
/// <para>The token is a statement, not a session: nothing is stored when it
/// is issued. What makes replaying it harmless is the write it leads to —
/// see <see cref="AssistantIds"/>.</para>
/// </summary>
public interface IConfirmationTokens
{
    (string Token, DateTimeOffset ExpiresAt) Issue(EatenRatingConfirmation what);

    /// <summary>
    /// The contents if the signature holds, with whether its time has
    /// passed; <c>null</c> for anything not issued here.
    /// </summary>
    (EatenRatingConfirmation What, bool Expired)? Read(string token);

    /// <summary>Signs a pending "mark this meal eaten" question.</summary>
    (string Token, DateTimeOffset ExpiresAt) IssueMark(MealMarkConfirmation what);

    /// <summary>The contents if the signature holds, with whether it is past
    /// its time; <c>null</c> for anything not issued here.</summary>
    (MealMarkConfirmation What, bool Expired)? ReadMark(string token);

    /// <summary>The question the assistant just asked, signed.</summary>
    (string Token, DateTimeOffset ExpiresAt) IssueContext(
        PendingClarification what);

    /// <summary>
    /// What was being asked, if the signature holds and the time has not
    /// passed. Unlike <see cref="Read"/> there is no "expired" case to
    /// report: a stale question is simply forgotten, and the sentence goes
    /// to the model as if nothing had been asked.
    /// </summary>
    PendingClarification? ReadContext(string token);
}

/// <summary>
/// How many commands a user may still send to the model. Asked only when the
/// model is about to be called: a confirmation or a repeated answer costs
/// nothing and must never be refused for lack of quota.
/// </summary>
public interface IAssistantQuota
{
    /// <summary>Uses one, or <c>false</c> when there is none left.</summary>
    bool TryTake(string uid);
}

/// <summary>
/// One holder at a time for a key, across every instance of this server.
/// </summary>
public interface IRequestLock
{
    /// <summary><c>null</c> when another request still holds it.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string key, CancellationToken ct);
}

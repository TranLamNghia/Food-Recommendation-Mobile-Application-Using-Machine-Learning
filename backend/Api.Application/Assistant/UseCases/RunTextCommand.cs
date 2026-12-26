using Api.Abstractions;
using Api.Http;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Assistant;

/// <summary>
/// One sentence in, one function carried out — specification §7.12.1.
/// </summary>
///
/// <remarks>
/// The model is asked once and never sees a result, so there is no loop to
/// bound: it picks, the server acts, the server words the answer.
/// </remarks>
public sealed class RunTextCommand(
    MealReferences meals,
    IAssistantModel model,
    IAssistantQuota quota,
    AssistantFunctions functions,
    IConfirmationTokens tokens,
    ILogger<RunTextCommand> log)
{
    public async Task<UseCaseResult<TextCommandResponse>> HandleAsync(
        string uid, TextCommandRequest req, CancellationToken ct)
    {
        var hasText = !string.IsNullOrWhiteSpace(req.Text);
        var hasToken = !string.IsNullOrWhiteSpace(req.ConfirmationToken);
        if (hasText == hasToken)
        {
            return UseCaseError.Invalid(
                "text", "Gửi đúng một trong hai: câu lệnh hoặc mã xác nhận");
        }
        if (hasToken)
        {
            return await functions.ConfirmAsync(
                uid, req.ConfirmationToken!.Trim(), ct);
        }

        if (Normalise(req.RequestId) is not { } requestId)
        {
            return BadRequestId;
        }

        // Before the model: a retry of something already done must not
        // depend on the model reading the sentence the same way twice.
        if (await functions.ReplayAsync(uid, requestId, ct) is { } done)
        {
            return done;
        }

        var text = req.Text!.Trim();

        // Answering the assistant's own question, before the model and
        // before the quota: the context says what was asked, so a bare
        // "Phở bò" or "4 sao" needs no second opinion. It also costs no
        // lượt — the user is finishing one command, not starting another.
        if (await TryResumeAsync(uid, requestId, text, req.ContextToken, ct)
            is { } resumed)
        {
            return resumed;
        }

        if (!quota.TryTake(uid))
        {
            return OutOfQuota;
        }
        return await CarryOutAsync(uid, requestId, text, ct);
    }

    /// <summary>
    /// Finishes a question the assistant itself asked, or <c>null</c> when
    /// this sentence is not an answer to one.
    ///
    /// <para>Shared by both halves of §7.12: a spoken answer and a typed
    /// one are the same situation once the words are known. A token that is
    /// missing, forged, expired or somebody else's reads as no context at
    /// all — the sentence simply goes to the model.</para>
    /// </summary>
    public async Task<UseCaseResult<TextCommandResponse>?> TryResumeAsync(
        string uid, string requestId, string text, string? contextToken,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contextToken)
            || tokens.ReadContext(contextToken.Trim()) is not { } pending
            || pending.UserId != uid)
        {
            return null;
        }

        var known = await meals.ReadAsync(uid, ct);
        if (functions.ResumeAsync(uid, requestId, text, pending, known, ct)
            is not { } resumed)
        {
            return null;
        }

        // The dish is named so a log reads as a conversation: the question
        // asked, then the answer taken. The sentence itself is still not
        // logged — it is what somebody said.
        log.LogInformation(
            "Assistant {RequestId} for {User}: resumed {Intent} about "
            + "{Dish} from the clarification, without the model.",
            requestId, uid, pending.Intent,
            pending.FoodName ?? "an unnamed dish");
        return await resumed;
    }

    /// <summary>
    /// From a sentence to its result, for a request already checked, not yet
    /// carried out, and paid for.
    /// </summary>
    public async Task<UseCaseResult<TextCommandResponse>> CarryOutAsync(
        string uid, string requestId, string text, CancellationToken ct)
    {
        var known = await meals.ReadAsync(uid, ct);
        var calls = await model.ChooseAsync(
            AssistantPrompt.UserMessage(text, Clock.Now, known), ct);
        if (calls is null)
        {
            return Unavailable;
        }

        // The sentence itself is not logged: it is what somebody said.
        log.LogInformation(
            "Assistant {RequestId} for {User}: {Calls}, {Dishes} dish(es) in "
            + "context.",
            requestId, uid,
            calls.Count == 0
                ? "no function"
                : string.Join(" + ", calls.Select(c => c.Name)),
            known.Count);

        return calls.Count switch
        {
            0 => Unsupported(requestId),
            1 => await functions.RunAsync(
                uid, requestId, text, calls[0], known, ct),
            // Not the first of them: a `requestId` covers one write, and
            // doing half of what was asked while reporting success is worse
            // than asking.
            _ => new TextCommandResponse
            {
                RequestId = requestId,
                Status = AssistantStatus.ClarificationRequired,
                Message = "Mình chỉ làm được một việc mỗi lần. Bạn nói từng "
                    + "việc một nhé.",
            },
        };
    }

    /// <summary>
    /// One spelling, so <c>{ABC…}</c> and <c>abc…</c> are the same request.
    /// </summary>
    public static string? Normalise(string? requestId)
        => Guid.TryParse(requestId, out var id) ? id.ToString("D") : null;

    public static UseCaseError BadRequestId => UseCaseError.Invalid(
        "requestId", "Thiếu mã yêu cầu, hoặc không phải UUID");

    public static UseCaseError OutOfQuota => new(
        429, ErrorCode.RateLimited,
        "Bạn đã dùng hết lượt trợ lý, vui lòng thử lại sau");

    public static UseCaseError Unavailable => new(
        503, ErrorCode.AiUnavailable,
        "Trợ lý chưa trả lời được, vui lòng thử lại sau");

    public static TextCommandResponse Unsupported(string requestId)
        => new()
        {
            RequestId = requestId,
            Status = AssistantStatus.Unsupported,
            Message = "Mình chưa làm được việc này. Mình có thể xem lại món "
                + "đã ăn, đánh giá món đã ăn, hoặc xem món được gợi ý.",
        };
}

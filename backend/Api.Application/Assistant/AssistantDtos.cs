using System.ComponentModel.DataAnnotations;
using Api.Diary;
using Api.Planning;

namespace Api.Assistant;

/// <summary>
/// One command, or the answer to a confirmation this API asked for —
/// specification §7.12.1. Exactly one of <see cref="Text"/> and
/// <see cref="ConfirmationToken"/>.
/// </summary>
public sealed class TextCommandRequest
{
    public const int MaxTextLength = 500;

    /// <summary>
    /// A UUID the client makes for each thing the user says, and sends
    /// again unchanged when it retries. Required with <see cref="Text"/>;
    /// a confirmation carries its own inside the token.
    /// </summary>
    public string? RequestId { get; init; }

    [StringLength(MaxTextLength, ErrorMessage = "Câu lệnh tối đa 500 ký tự")]
    public string? Text { get; init; }

    [StringLength(2000, ErrorMessage = "Mã xác nhận không hợp lệ")]
    public string? ConfirmationToken { get; init; }

    /// <summary>
    /// The <c>contextToken</c> from the clarification being answered, when
    /// this sentence is an answer to one.
    ///
    /// <para>Optional and advisory: a sentence that does not fit the
    /// question goes to the model as if this were absent, so the user is
    /// never trapped in a conversation they have moved on from.</para>
    /// </summary>
    public string? ContextToken { get; init; }
}

/// <summary>What <see cref="TextCommandResponse.Status"/> can say.</summary>
public static class AssistantStatus
{
    /// <summary>Done, or read. <c>message</c> says what happened.</summary>
    public const string Completed = "completed";

    /// <summary>Nothing written yet; show the confirm button.</summary>
    public const string ConfirmationRequired = "confirmation_required";

    /// <summary>Nothing written; the user has to say it again, better.</summary>
    public const string ClarificationRequired = "clarification_required";

    /// <summary>Understood as something this assistant does not do.</summary>
    public const string Unsupported = "unsupported";
}

public sealed class TextCommandResponse
{
    public string RequestId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;

    /// <summary>The function chosen, or <c>null</c> when none was.</summary>
    public string? Intent { get; init; }

    /// <summary>
    /// Vietnamese, ready to show. Always written by this backend from what
    /// it did — never the model's own words, so it cannot claim a success
    /// that did not happen.
    /// </summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>
    /// What was heard, for a voice command, so the user can see a mishearing
    /// for what it is. <c>null</c> for text and for a repeated answer.
    /// </summary>
    public string? Transcript { get; set; }

    /// <summary>
    /// <c>true</c> when this request had already been carried out and this
    /// is its result being repeated. Nothing new was written.
    /// </summary>
    public bool Replayed { get; init; }

    public AssistantRatingDto? Rating { get; init; }

    /// <summary>What a finished mark_meal_eaten / unmark_meal wrote.</summary>
    public AssistantMarkDto? Marked { get; init; }
    public FoodDiaryResponse? RecentMeals { get; init; }
    public AssistantPlanDto? Recommendations { get; init; }

    /// <summary>The dishes to choose between, when several matched.</summary>
    public List<AssistantFoodOptionDto>? Options { get; init; }

    public AssistantConfirmationDto? Confirmation { get; init; }

    /// <summary>
    /// Sent with a clarification: what the assistant is asking about.
    /// The client sends it back with the answer, in
    /// <c>TextCommandRequest.ContextToken</c>.
    ///
    /// <para>Carries no authority — it cannot write anything, it only says
    /// what the question was. Ignoring it costs the user nothing but a
    /// repeat.</para>
    /// </summary>
    public string? ContextToken { get; init; }

    /// <summary>When [ContextToken] stops being read.</summary>
    public DateTimeOffset? ContextExpiresAt { get; init; }
}

/// <summary>
/// A stored rating. Not <c>FeedbackResponse</c>: that one carries
/// <c>profileUpdated</c>, which a repeated answer cannot know.
/// </summary>
public sealed class AssistantRatingDto
{
    public string Id { get; init; } = string.Empty;
    public string FoodId { get; init; } = string.Empty;
    public string FoodName { get; init; } = string.Empty;
    public int Rating { get; init; }

    /// <summary>
    /// The day of the sitting this rating is about — not the day it was
    /// rated, which is <see cref="CreatedAt"/>. "Tối qua ăn phở ngon, bốn sao"
    /// is stored today and belongs to yesterday's dinner.
    ///
    /// <para>Here because the diary opens one day at a time: without it the
    /// app knows which dish was rated and not which page it is on, and
    /// <c>AssistantDestination.of</c> on the client has nowhere to point.
    /// Before this field the day reached the client only inside a
    /// <see cref="AssistantConfirmationDto"/> — so a dish already in the
    /// diary, which is rated without any confirmation at all, pointed
    /// nowhere.</para>
    ///
    /// <para><c>null</c> on a replayed answer: a stored rating row knows its
    /// dish, not its sitting, and a retry is answered before the week of
    /// meals has been read.</para>
    /// </summary>
    public DateOnly? Date { get; init; }

    public DateTime CreatedAt { get; init; }
}

/// <summary>
/// The dishes a finished <c>mark_meal_eaten</c> or <c>unmark_meal</c> acted
/// on — enough for the app to offer "Mở thực đơn" and point at the right
/// line.
/// </summary>
public sealed class AssistantMarkDto
{
    /// <summary>
    /// Always today. The assistant refuses any other day, and that refusal
    /// is what makes this safe to rely on.
    /// </summary>
    public DateOnly Date { get; init; }

    /// <summary><c>true</c> when the dishes went back to the plan.</summary>
    public bool Unmarked { get; init; }

    public List<string> MealTypes { get; init; } = [];
    public List<string> FoodIds { get; init; } = [];
    public List<string> FoodNames { get; init; } = [];
}

/// <summary>The plan's meals, without the dishes swapped out of it.</summary>
public sealed class AssistantPlanDto
{
    public string PlanId { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public List<MealDto> Meals { get; init; } = [];
}

public sealed class AssistantFoodOptionDto
{
    public string FoodId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}

/// <summary>
/// What the confirm button is about to do. The same facts are inside the
/// signed token; these copies are for the screen and are never read back.
/// </summary>
public sealed class AssistantConfirmationDto
{
    public string Token { get; init; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; init; }
    public string FoodId { get; init; } = string.Empty;
    public string FoodName { get; init; } = string.Empty;
    public DateOnly Date { get; init; }
    public string MealType { get; init; } = string.Empty;
    public int Rating { get; init; }
}

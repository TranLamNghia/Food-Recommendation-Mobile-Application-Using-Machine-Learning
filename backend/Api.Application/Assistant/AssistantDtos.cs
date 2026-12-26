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
    public FoodDiaryResponse? RecentMeals { get; init; }
    public AssistantPlanDto? Recommendations { get; init; }

    /// <summary>The dishes to choose between, when several matched.</summary>
    public List<AssistantFoodOptionDto>? Options { get; init; }

    public AssistantConfirmationDto? Confirmation { get; init; }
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
    public DateTime CreatedAt { get; init; }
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

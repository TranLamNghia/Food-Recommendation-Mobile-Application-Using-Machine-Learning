using Api.Profile;
using System.ComponentModel.DataAnnotations;

namespace Api.Onboarding;

/// <summary>§7.4 — what the user has ticked so far.</summary>
public sealed class CandidateCountRequest
{
    /// <summary>
    /// May be empty, and an empty list means <b>no restriction</b> — the
    /// first view of the screen. It is not read as "whatever this user has
    /// on file", which is the distinction the screen depends on.
    /// </summary>
    [MaxLength(CountCandidates.MaxConditions,
               ErrorMessage = "Quá nhiều bệnh lý trong một lần gửi")]
    public List<ConditionChoiceDto>? Conditions { get; init; }
}

/// <summary>One condition, with the severity the user picked.</summary>
public sealed class ConditionChoiceDto
{
    /// <summary>
    /// <c>conditions.id</c>. A <c>uint</c> because the column is
    /// <c>INT UNSIGNED</c> — the same type
    /// <c>Api.Profile.UpsertConditionDto</c> uses, so the two endpoints that
    /// take a condition id take the same thing.
    /// </summary>
    [Required(ErrorMessage = "Thiếu mã bệnh lý")]
    public uint? ConditionId { get; init; }

    /// <summary><c>mild</c> · <c>moderate</c> · <c>severe</c>.</summary>
    [InEnum(nameof(Enums.Severity))]
    public string? Severity { get; init; }
}

/// <summary>
/// What the filter screen shows: the catalogue narrowing as the user answers.
/// </summary>
public sealed class CandidateCountResponse
{
    /// <summary>Active foods before anything was declared.</summary>
    public int TotalFoods { get; init; }

    /// <summary>What is left that this user may eat.</summary>
    public int RemainingFoods { get; init; }

    /// <summary>
    /// The difference, which is the number the screen animates. Sent rather
    /// than left to the client to subtract, so the figure the user sees and
    /// the figure in the log are the same arithmetic.
    /// </summary>
    public int RemovedFoods { get; init; }

    /// <summary>
    /// The remainder by <c>dish_role</c> — ENUM codes, which the app
    /// translates before the UI.
    ///
    /// <para>Reported, and deliberately not used to refuse anything: the
    /// filtering goes by the declared conditions alone. It is here because
    /// the total is not the figure that binds. 102 foods with 2 of them in
    /// the <c>side_protein</c> role still builds a lunch — with no
    /// alternative to offer and nothing for the exploration mechanism to
    /// draw.</para>
    /// </summary>
    public IReadOnlyDictionary<string, int> ByDishRole { get; init; }
        = new Dictionary<string, int>();

    /// <summary>
    /// Roles a plan cannot be assembled without that have nothing left in
    /// them. Non-empty means no meal plan is possible, whatever the total
    /// says.
    /// </summary>
    public IReadOnlyList<string> EmptyRequiredRoles { get; init; } = [];

    /// <summary>Whether a full-size taste survey can still be drawn.</summary>
    public bool EnoughForSurvey { get; init; }

    public int SurveyDeckSize { get; init; }

    /// <summary>
    /// Vietnamese sentences for the screen, when there is something worth
    /// saying. Empty is the normal case.
    /// </summary>
    public List<string> Notes { get; init; } = [];
}

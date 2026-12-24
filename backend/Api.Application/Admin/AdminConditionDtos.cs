using System.ComponentModel.DataAnnotations;

namespace Api.Admin;

/// <summary>
/// One condition with every rule attached — specification §7.11.7.
/// </summary>
public sealed class AdminConditionDto
{
    public uint Id { get; init; }

    /// <summary>
    /// The stable key clients match on, not the display name. Both are
    /// returned because the admin page shows one and an integration keys on
    /// the other, and `name_vi` is editable prose.
    /// </summary>
    public string Code { get; init; } = string.Empty;

    public string NameVi { get; init; } = string.Empty;
    public string ConditionType { get; init; } = string.Empty;
    public string? Description { get; init; }

    /// <summary>
    /// How many accounts have declared this condition. The figure that
    /// turns "this threshold is strict" into "this threshold is strict for
    /// six people", which is the only form of it anybody can act on.
    /// </summary>
    public int AffectedUsers { get; init; }

    public List<AdminConditionRuleDto> Rules { get; init; } = [];
}

/// <summary>One rule of one condition.</summary>
public sealed class AdminConditionRuleDto
{
    public string Id { get; init; } = string.Empty;
    public string RuleType { get; init; } = string.Empty;

    public uint? TagId { get; init; }

    /// <summary>
    /// The tag's Vietnamese name, so the page need not resolve it. Null for
    /// a <c>nutrient_limit</c> rule, which carries no tag.
    /// </summary>
    public string? TagName { get; init; }

    public string? Nutrient { get; init; }
    public string? Comparator { get; init; }
    public decimal? Threshold { get; init; }
    public string Scope { get; init; } = string.Empty;
    public bool IsHard { get; init; }
    public decimal? Penalty { get; init; }
    public string SeverityMin { get; init; } = string.Empty;

    /// <summary>
    /// <c>definitional</c> · <c>published</c> · <c>derived</c> ·
    /// <c>unsupported</c>.
    ///
    /// <para>Not decoration and not optional. Only a <c>published</c> rule
    /// can cite a source in the report, and the schema's
    /// <c>chk_rule_evidence</c> ties the level to the rule type: a tag rule
    /// is <c>definitional</c> by construction — fish sauce IS seafood —
    /// while a numeric threshold never can be.</para>
    /// </summary>
    public string EvidenceLevel { get; init; } = string.Empty;

    public string? Note { get; init; }
}

/// <summary>
/// The body of <c>PUT /admin/condition-rules/{id}</c> — specification
/// §7.11.8.
/// </summary>
public sealed class AdminConditionRuleUpdateRequest
{
    [Required(ErrorMessage = "Thiếu bệnh lý")]
    public uint? ConditionId { get; init; }

    [Required(ErrorMessage = "Thiếu loại quy tắc")]
    public string? RuleType { get; init; }

    public uint? TagId { get; init; }
    public string? Nutrient { get; init; }
    public string? Comparator { get; init; }

    [Range(typeof(decimal), "0", "100000",
           ParseLimitsInInvariantCulture = true,
           ConvertValueInInvariantCulture = true,
           ErrorMessage = "Ngưỡng phải từ 0 trở lên")]
    public decimal? Threshold { get; init; }

    [Required(ErrorMessage = "Thiếu phạm vi áp dụng")]
    public string? Scope { get; init; }

    [Required(ErrorMessage = "Thiếu mức cứng hoặc mềm")]
    public bool? IsHard { get; init; }

    [Range(typeof(decimal), "0", "1", ParseLimitsInInvariantCulture = true,
           ConvertValueInInvariantCulture = true,
           ErrorMessage = "Mức phạt là một hệ số trong [0, 1]")]
    public decimal? Penalty { get; init; }

    [Required(ErrorMessage = "Thiếu mức độ bệnh tối thiểu")]
    public string? SeverityMin { get; init; }

    /// <summary>
    /// Required, per §7.11.8's closing note: a rule whose <c>note</c> cites
    /// a source has to declare the matching level, and getting it wrong is
    /// a <c>400</c> rather than a <c>422</c> — it is a malformed rule, not
    /// an unworkable one.
    /// </summary>
    [Required(ErrorMessage = "Thiếu mức bằng chứng")]
    public string? EvidenceLevel { get; init; }

    [StringLength(500, ErrorMessage = "Ghi chú tối đa 500 ký tự")]
    public string? Note { get; init; }
}

/// <summary>
/// What <c>PUT /admin/condition-rules/{id}</c> answers — the saved rule and
/// what it costs, per §7.11.8.
/// </summary>
public sealed class AdminConditionRuleUpdateResponse
{
    public AdminConditionRuleDto Rule { get; init; } = new();
    public RuleImpact Impact { get; init; } = new();

    /// <summary>
    /// What the rule does to the catalogue, measured <b>before</b> it is
    /// saved.
    ///
    /// <para>This is the whole point of the endpoint. A threshold that is
    /// too strict raises no error when stored — it raises
    /// <c>NO_FEASIBLE_PLAN</c> for each person with that condition, the
    /// next morning, and by then nobody connects the two events. Measured
    /// on the real catalogue: a 600 mg per-serving sodium limit left 2 of
    /// 60 <c>main</c> dishes, and Step 4 could not assemble a meal.</para>
    /// </summary>
    public sealed class RuleImpact
    {
        /// <summary>
        /// Dishes left per role once the rule applies, at the most severe
        /// level so the worst case is what gets reported.
        /// </summary>
        public Dictionary<string, int> FoodsRemaining { get; init; } = [];

        public int FoodsRemainingTotal { get; init; }

        /// <summary>
        /// Required roles of the meal structure with nothing left in them.
        /// Non-empty is what makes the answer <c>422</c>: no plan can be
        /// assembled at all, and the page needs to know which role emptied
        /// rather than only that something did.
        /// </summary>
        public List<string> EmptyRequiredRoles { get; init; } = [];

        public int AffectedUsers { get; init; }

        /// <summary>
        /// How many already-generated plans hold a dish the rule now
        /// forbids, so somebody can decide whether to rebuild them. A plan
        /// is not rebuilt automatically — it may be a past day the user has
        /// already eaten, and rewriting history is worse than a stale plan.
        /// </summary>
        public int PlansToRegenerate { get; init; }
    }
}

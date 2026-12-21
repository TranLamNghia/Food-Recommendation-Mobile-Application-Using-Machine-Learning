namespace Api.Admin;

/// <summary>
/// Cohort figures — specification §7.11.5.
///
/// <para><b>Counts only, never a person.</b> No email, no name, no
/// measurement, not even an id. Somebody who needs to look at one account
/// uses §7.11.3, which is the endpoint that says out loud that it is
/// returning accounts. Keeping the two apart is what stops a "quick
/// breakdown by condition" turning into a list of who has what.</para>
/// </summary>
public sealed class AdminUserStatsResponse
{
    public int TotalUsers { get; init; }

    /// <summary>
    /// Accounts per recommender stage, with all four ENUM keys always
    /// present so the admin page can draw four bars without checking.
    ///
    /// <para>Accounts with no preference-profile row are counted in
    /// <see cref="NoProfile"/> rather than folded into <c>cold</c>: having
    /// nothing computed is a different state from having it computed and
    /// come out empty, and merging them would make the <c>cold</c> bar read
    /// as a recommender problem when it is really a brand-new sign-up.</para>
    /// </summary>
    public Dictionary<string, int> ByStage { get; init; } = [];

    public int NoProfile { get; init; }

    /// <summary>
    /// Share of accounts that finished onboarding, 0–100, one decimal.
    /// </summary>
    public decimal OnboardingCompletionPct { get; init; }

    /// <summary>
    /// Training signals per ISO week, oldest first, as
    /// <c>{ "week": "2026-W46", "count": 412 }</c>.
    ///
    /// <para>Weeks with no signal are left out rather than zero-filled. The
    /// alternative needs a calendar table or a loop in C#, and the admin
    /// page already has to handle a gap — the data starts somewhere.</para>
    /// </summary>
    public List<WeekCount> SignalsByWeek { get; init; } = [];

    /// <summary>
    /// Signals per source, keyed by the <b>seven ENUM values</b> of
    /// <c>ml_training_samples.source</c>, all seven always present.
    ///
    /// <para>§7.11.5 is explicit about this because an earlier draft of the
    /// specification used <c>rating</c> and <c>onboarding_swipe</c> — two
    /// strings that are not in the ENUM. A page reading those keys shows
    /// every cell as 0 and reports no error at all.</para>
    /// </summary>
    public Dictionary<string, int> BySignalSource { get; init; } = [];

    /// <summary>
    /// The most-declared conditions, by how many accounts declared each.
    /// Names, not ids, because this is read by a person.
    /// </summary>
    public List<ConditionCount> TopConditions { get; init; } = [];

    /// <summary>
    /// <c>true</c> when the chosen range holds no account at all, so the
    /// page shows an empty table instead of charting nothing. §7.11.5 asks
    /// for the flag rather than letting the caller infer it from zeros,
    /// since every count being 0 is also what a real quiet week looks like.
    /// </summary>
    public bool Empty { get; init; }

    public sealed class WeekCount
    {
        public string Week { get; init; } = string.Empty;
        public int Count { get; init; }
    }

    public sealed class ConditionCount
    {
        public string ConditionName { get; init; } = string.Empty;
        public int Users { get; init; }
    }
}

/// <summary>
/// Catalogue figures — specification §7.11.6.
///
/// <para>Every number here is measured, none is a literal. The
/// specification's example block reads <c>totalFoods: 318</c> and
/// <c>spiceCoverage {24, 318}</c>, which were true of the catalogue when it
/// was written and are not now; it is an illustration, not a contract.</para>
/// </summary>
public sealed class AdminFoodStatsResponse
{
    public int TotalFoods { get; init; }

    /// <summary>
    /// Active dishes, counted apart from <see cref="TotalFoods"/>. Retiring
    /// a dish leaves the row in place, so a total on its own cannot say how
    /// much of the catalogue is actually offered.
    /// </summary>
    public int ActiveFoods { get; init; }

    public List<CategoryCount> ByCategory { get; init; } = [];

    /// <summary>
    /// Dishes per role, all seven <c>dish_role</c> ENUM keys present. A
    /// role at 0 is the fact worth seeing: Step 4 cannot assemble a meal
    /// that needs it.
    /// </summary>
    public Dictionary<string, int> ByDishRole { get; init; } = [];

    /// <summary>
    /// How many dishes are missing each nutrition column, by schema name.
    ///
    /// <para>This is the figure the F1 filter's blind spots are measured
    /// in: a threshold on a nutrient most dishes do not carry is unenforced
    /// rather than satisfied, and nothing anywhere reports that.</para>
    /// </summary>
    public Dictionary<string, int> MissingNutrition { get; init; } = [];

    /// <summary>
    /// How many dishes carry a spice level above 0, out of the total.
    ///
    /// <para>Here because the vector's "spice" dimension is only as useful
    /// as this ratio: when nearly every dish is 0, the dimension is noise
    /// and a stated spice preference cannot be learned. A tracked
    /// limitation, not decoration.</para>
    /// </summary>
    public Coverage SpiceCoverage { get; init; } = new();

    /// <summary>
    /// <c>false</c> while <c>foods.popularity_score</c> is too sparse to
    /// rank with — <b>a conclusion, not an empty cell</b>, in §7.11.6's
    /// words.
    ///
    /// <para>The specification explains it as "all 318 foods are 0", which
    /// was the state then. It is no longer: the column has been computed
    /// and 45 of 771 dishes carry a score. That is still not usable, and
    /// for a sharper reason than before — a column that is non-zero exactly
    /// on the dishes somebody was asked about ranks by "has this been
    /// surveyed", not by popularity. <see cref="PopularityCoverage"/> is
    /// returned so the page can say which of the two situations it is
    /// in.</para>
    /// </summary>
    public bool PopularityUsable { get; init; }

    public Coverage PopularityCoverage { get; init; } = new();

    /// <summary>
    /// Why <see cref="PopularityUsable"/> is false, in Vietnamese, for the
    /// page to show in place of a ranking table. Empty when it is true.
    /// </summary>
    public string? PopularityNote { get; init; }

    public sealed class CategoryCount
    {
        public string CategoryName { get; init; } = string.Empty;
        public int Count { get; init; }
    }

    public sealed class Coverage
    {
        public int NonZero { get; init; }
        public int Total { get; init; }
    }
}

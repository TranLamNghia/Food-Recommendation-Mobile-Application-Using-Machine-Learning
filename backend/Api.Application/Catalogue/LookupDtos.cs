namespace Api.Catalogue;

/// <summary>One row of §7.3.1 — a condition, allergy, intolerance or diet.</summary>
public sealed class ConditionDto
{
    /// <summary>
    /// <c>conditions.id</c>, which is what
    /// <c>POST /onboarding/candidates/count</c> and
    /// <c>PUT /profile/conditions</c> both take.
    /// </summary>
    public uint Id { get; init; }

    /// <summary>
    /// <c>conditions.code</c> - stable across databases, unlike [Id].
    ///
    /// <para>This is what a client matches its own list against. The app
    /// ships a curated set of questions, with its own icons and wording,
    /// and uses this to find each one's id. Hard-coding the id would work
    /// on one database and silently mean a different condition on
    /// another, because <c>id</c> is <c>AUTO_INCREMENT</c> and follows
    /// the seed's insert order.</para>
    /// </summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Vietnamese, as <c>name_vi</c> stores it.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>
    /// <c>disease</c> · <c>allergy</c> · <c>intolerance</c> · <c>diet</c> —
    /// an ENUM code, for the app to group the list by.
    /// </summary>
    public string ConditionType { get; init; } = string.Empty;

    /// <summary>
    /// What the condition means for eating, in Vietnamese. <c>null</c> where
    /// the row has none — not an empty string, so the app can tell "no
    /// description" from "an empty one" (§10.3).
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>One row of §7.3.2.</summary>
public sealed class FoodCategoryDto
{
    public string Id { get; init; } = string.Empty;

    /// <summary>Vietnamese free text — "Món nước", "Món canh".</summary>
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }
    public string? IconUrl { get; init; }
}

/// <summary>One row of §7.3.3.</summary>
public sealed class TagDto
{
    public uint Id { get; init; }
    public string NameVi { get; init; } = string.Empty;

    /// <summary>
    /// <c>allergen</c> · <c>diet</c> · <c>nutrition</c>. There is no
    /// <c>taste</c> type: salty and sweet are measured vector dimensions
    /// computed from <c>sodium_mg</c> and <c>sugar_g</c>, and sour and bitter
    /// are not published by any source this project uses.
    /// </summary>
    public string TagType { get; init; } = string.Empty;

    /// <summary>
    /// Not in §7.3.3's example, and included because the column exists and
    /// carries the explanation of what the tag means — the one thing a user
    /// looking at "Giàu purin" needs.
    /// </summary>
    public string? Description { get; init; }
}

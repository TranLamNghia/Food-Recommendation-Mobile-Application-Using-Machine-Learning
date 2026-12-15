namespace Api.Nutrition;

/// <summary>
/// How a number is rounded before it reaches a user.
/// </summary>
///
/// <remarks>
/// <para><c>Round2</c> was copied into six files and <c>Pct</c> into two.
/// All six agreed on <c>MidpointRounding.AwayFromZero</c>, which is the
/// part that matters and the part easiest to get wrong: .NET's default is
/// banker's rounding, so <c>Math.Round(2.5m, 0)</c> is <b>2</b>. A seventh
/// copy written from memory would very likely have been the default one,
/// and 12.345 g of fat would then round down in one screen and up in
/// another with nothing to explain the difference.</para>
///
/// <para>Two decimals because that is what the nutrition columns hold —
/// <c>DECIMAL(8,2)</c> and friends. Rounding further here would show a
/// figure the database cannot store, and rounding less would show digits
/// the source data never had.</para>
/// </remarks>
public static class Figures
{
    /// <summary>Two decimals, away from zero.</summary>
    public static decimal Round2(decimal value)
        => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The same, for a column that may hold nothing.
    ///
    /// <para><c>null</c> stays <c>null</c>: a nutrient nobody has measured
    /// is not the same as a nutrient measured at zero, and rounding must
    /// not be the step that quietly turns one into the other.</para>
    /// </summary>
    public static decimal? Round2(decimal? value)
        => value is { } v ? Round2(v) : null;

    /// <summary>
    /// The same, for a figure that arrived as a <c>double</c> — step 4's
    /// arithmetic is double-precision, and the conversion belongs at the
    /// boundary rather than at each call site.
    /// </summary>
    public static decimal Round2(double value)
        => Math.Round((decimal)value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// <paramref name="part"/> as a percentage of <paramref name="whole"/>,
    /// to one decimal.
    ///
    /// <para>A whole of zero gives <c>0</c>, not an error and not infinity:
    /// a day with no energy target has met none of it, and that is a number
    /// a screen can print.</para>
    /// </summary>
    public static decimal Pct(decimal part, decimal whole)
        => whole <= 0m
            ? 0m
            : Math.Round(100m * part / whole, 1, MidpointRounding.AwayFromZero);
}

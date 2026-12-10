namespace Api.Http;

/// <summary>
/// The browser origins a deployed API answers, as named in
/// <c>CORS_ORIGINS</c>.
/// </summary>
///
/// <remarks>
/// <para>Its own file so a test can reach it. The parsing is small, but
/// what it decides is not: an empty result means the API carries NO CORS
/// policy, and a browser then refuses every call the administration
/// console makes — before the server sees one. Getting a trailing comma
/// wrong should not be able to do that silently.</para>
/// </remarks>
public static class CorsOrigins
{
    /// <summary>
    /// Split on commas, trim, drop blanks.
    /// </summary>
    ///
    /// <remarks>
    /// <para>Nothing is invented. An absent or blank variable gives an
    /// empty array, and the caller leaves the API with no policy rather
    /// than guessing an origin or opening it to everyone. A deployment
    /// that forgot to name its console should fail where somebody can see
    /// it, not serve the whole internet.</para>
    ///
    /// <para>A trailing slash is removed because that is the most common
    /// way to write an origin wrong, and CORS matching is exact: the
    /// browser sends `https://admin.example.com` and a policy holding
    /// `https://admin.example.com/` never matches it. Nothing else is
    /// normalised — a wrong scheme or a stray path is left to fail
    /// loudly instead of being quietly repaired into something the person
    /// did not write.</para>
    /// </remarks>
    public static string[] Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        return [.. value
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(origin => origin.Trim().TrimEnd('/'))
            .Where(origin => origin.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}

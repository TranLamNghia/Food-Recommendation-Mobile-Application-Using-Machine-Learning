using Api.Ml;

namespace Api.Catalogue;

/// <summary>
/// Reading a safety answer the way the catalogue needs it.
/// </summary>
public static class FoodSafety
{
    /// <summary>
    /// The foods this user may <b>eat</b>, out of a safety answer.
    ///
    /// <para>Not simply <c>SafeFoodIds</c>. Since the F1 filter also
    /// subtracts the dishes the user asked not to be suggested, a dish whose
    /// only reason is <c>userChoice</c> comes back "unsafe" while being
    /// perfectly safe to eat. The catalogue is about health — one screen
    /// hides dishes, the other prints a warning — so it has to look past
    /// that reason, or blocking a dish would delete it from search and the
    /// screen that unblocks it is the one it disappeared from.</para>
    /// </summary>
    public static HashSet<string> EdibleIds(MlFoodSafetyResponse answer)
    {
        var ids = answer.SafeFoodIds.ToHashSet();
        foreach (var entry in answer.Unsafe)
        {
            if (entry.Reasons.Count > 0 && entry.Reasons.All(r => r.UserChoice))
            {
                ids.Add(entry.FoodId);
            }
        }
        return ids;
    }
}

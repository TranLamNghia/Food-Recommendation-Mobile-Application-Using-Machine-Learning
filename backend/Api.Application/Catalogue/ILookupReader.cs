namespace Api.Catalogue;

/// <summary>
/// The three reference lists the app fills its pickers from — §7.3.
/// </summary>
///
/// <remarks>
/// <para>Read-only and shared by every user: there is no write side to
/// pair with, and nothing here depends on who is asking.</para>
/// </remarks>
public interface ILookupReader
{
    /// <summary>
    /// The conditions, allergies, intolerances and diets — optionally one
    /// type. By type then name, so the declaration screen can show the list
    /// in groups without sorting it again, and two calls never come back in
    /// a different order.
    /// </summary>
    Task<List<ConditionDto>> ConditionsAsync(string? type, CancellationToken ct);

    /// <summary>The food categories, by name.</summary>
    Task<List<FoodCategoryDto>> FoodCategoriesAsync(CancellationToken ct);

    /// <summary>The tag dictionary — optionally one type.</summary>
    Task<List<TagDto>> TagsAsync(string? type, CancellationToken ct);

    /// <summary>Which of these condition ids exist — §7.4.1 checks them.</summary>
    Task<List<uint>> KnownConditionIdsAsync(
        IReadOnlyCollection<uint> ids, CancellationToken ct);
}

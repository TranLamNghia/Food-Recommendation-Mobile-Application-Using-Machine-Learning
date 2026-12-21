namespace Api.Catalogue;

/// <summary>
/// Everything a food needs on screen, read once for a set of ids.
///
/// <para><b>Why one reader.</b> The taste survey (§7.4.1), the meal plan
/// (§7.6.1) and the replacement suggestions (§7.6.4) all show the same little
/// card: name, image, category, role, energy, serving. Written per endpoint,
/// that is the same four-table join three times, and three chances for one of
/// them to forget the category join and return an empty label.</para>
///
/// <para><b>Why the ML service does not send these fields.</b> It answers
/// with food <i>ids</i> only. The name and the category label are Vietnamese
/// free text in this database, and two layers formatting the same food is two
/// places for that text to drift. The ML service decides <i>which</i> foods;
/// this reader decides what they look like.</para>
///
/// <para>Note on language: <see cref="FoodCard.Name"/>,
/// <see cref="FoodCard.CategoryName"/> and <see cref="FoodCard.Tags"/> are
/// Vietnamese, because the columns behind them are
/// (<c>foods.name</c>, <c>food_categories.name</c>, <c>tags.name_vi</c>).
/// <see cref="FoodCard.DishRole"/> is an ENUM code and stays English — the
/// app translates it right before the UI.</para>
/// </summary>
public sealed record FoodCard
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public string DishRole { get; init; } = string.Empty;
    public int SpiceLevel { get; init; }
    public decimal CaloriesKcal { get; init; }
    public int ServingSizeG { get; init; }
    public List<string> Tags { get; init; } = [];
}

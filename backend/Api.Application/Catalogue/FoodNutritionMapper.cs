using Api.Entities;

namespace Api.Catalogue;

/// <summary>
/// The nutrition row as the API sends it.
///
/// <para>In the application layer and not beside the query, because it
/// touches nothing but a domain entity and a DTO: fifteen columns copied
/// across, no database and no HTTP. Anything that maps one of ours to
/// another of ours belongs here.</para>
/// </summary>
public static class FoodNutritionMapper
{
    /// <summary>
    /// The nutrition row as §7.5.2 sends it — fifteen columns copied across,
    /// nothing computed.
    /// </summary>
    public static FoodNutritionDto ToDto(FoodNutrition n)
        => new()
        {
            ServingSizeG = n.ServingSizeG,
            CaloriesKcal = n.CaloriesKcal,
            ProteinG = n.ProteinG,
            CarbsG = n.CarbsG,
            FatG = n.FatG,
            FiberG = n.FiberG,
            SugarG = n.SugarG,
            SodiumMg = n.SodiumMg,
            CholesterolMg = n.CholesterolMg,
            PurineMg = n.PurineMg,
            CalciumMg = n.CalciumMg,
            IronMg = n.IronMg,
            ZincMg = n.ZincMg,
            VitaminAMcg = n.VitaminAMcg,
            VitaminCMg = n.VitaminCMg,
        };
}

using System.ComponentModel.DataAnnotations;
using Api.Admin;
using Api.Catalogue;

namespace Api.Tests;

/// <summary>
/// §7.11.9's body — a dish added to the SHARED catalogue.
/// </summary>
///
/// <remarks>
/// <para>What these checks are really about is the difference between two
/// things that look alike. <c>POST /foods</c> writes a dish belonging to
/// one person; <c>POST /admin/foods</c> writes one belonging to nobody,
/// which every plan for every user is then built from. The request body
/// is the same type on purpose — so the rules cannot drift — and these
/// checks pin both the shared part and the one field that differs.</para>
/// </remarks>
public class AdminCreateFoodTests
{
    private static AdminCreateFoodRequest Valid(
        string name = "Canh rong biển đậu hũ",
        string? description = null,
        CreateFoodNutrition? nutrition = null)
        => new()
        {
            Name = name,
            CategoryId = "00000007-0000-4000-8000-000000000000",
            DishRole = "soup",
            ServingSizeG = 300,
            SpiceLevel = 0,
            Description = description,
            Nutrition = nutrition ?? new CreateFoodNutrition { Calories = 90 },
        };

    /// <summary>
    /// The same two-pass validation MVC performs: the body, then the
    /// nested nutrition object, which the validator does not descend into
    /// on its own.
    /// </summary>
    private static List<ValidationResult> Validate(AdminCreateFoodRequest req)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(
            req, new ValidationContext(req), results,
            validateAllProperties: true);
        if (req.Nutrition is { } n)
        {
            Validator.TryValidateObject(
                n, new ValidationContext(n), results,
                validateAllProperties: true);
        }
        return results;
    }

    [Fact]
    public void A_dish_with_a_name_a_category_a_role_and_energy_is_enough()
        => Assert.Empty(Validate(Valid()));

    /// <summary>
    /// The field §7.5.3 has no place for. A catalogue dish carries its
    /// recipe here — "Công thức: sữa đặc 50g + cùi dừa 48g" — and that is
    /// the whole reason this type exists rather than reusing §7.5.3's.
    /// </summary>
    [Fact]
    public void The_recipe_line_is_accepted()
        => Assert.Empty(Validate(Valid(
            description: "Công thức: rong biển khô 5g + đậu hũ non 150g")));

    [Fact]
    public void A_recipe_line_over_500_characters_is_refused()
        => Assert.NotEmpty(Validate(Valid(description: new string('x', 501))));

    /// <summary>
    /// Inheritance, not duplication — so a rule added to §7.5.3's body
    /// applies here too. If this ever fails, the two shapes have been
    /// pulled apart and the rules will drift from here on.
    /// </summary>
    [Fact]
    public void It_is_a_CreateFoodRequest()
        => Assert.IsAssignableFrom<CreateFoodRequest>(Valid());

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    public void A_name_shorter_than_two_characters_is_refused(string name)
        => Assert.NotEmpty(Validate(Valid(name: name)));

    [Fact]
    public void Energy_is_required()
        => Assert.NotEmpty(Validate(Valid(
            nutrition: new CreateFoodNutrition())));

    /// <summary>
    /// A figure left out stays NULL rather than becoming 0, and the
    /// request has to allow that: a 0 typed for "I do not know" is
    /// believed by the safety filter, and a dish with purine 0 passes the
    /// gout threshold it should have been held back by.
    /// </summary>
    [Fact]
    public void Nutrients_other_than_energy_may_be_left_out()
    {
        var req = Valid(nutrition: new CreateFoodNutrition { Calories = 90 });
        Assert.Empty(Validate(req));
        Assert.Null(req.Nutrition!.PurineMg);
        Assert.Null(req.Nutrition.SodiumMg);
        Assert.Null(req.Nutrition.SugarG);
    }

    [Fact]
    public void A_negative_nutrient_is_refused()
        => Assert.NotEmpty(Validate(Valid(
            nutrition: new CreateFoodNutrition
            {
                Calories = 90,
                PurineMg = -1,
            })));

    [Fact]
    public void A_dish_role_outside_the_enum_is_refused()
    {
        var req = Valid();
        var bad = new AdminCreateFoodRequest
        {
            Name = req.Name,
            CategoryId = req.CategoryId,
            DishRole = "mon_chinh",
            ServingSizeG = req.ServingSizeG,
            Nutrition = req.Nutrition,
        };
        Assert.NotEmpty(Validate(bad));
    }
}

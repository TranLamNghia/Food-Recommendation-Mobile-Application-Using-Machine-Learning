using Api.Abstractions;
using Api.Admin;
using Api.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using static Api.Tests.AssistantTests;

namespace Api.Tests;

/// <summary>
/// The two refusals of §7.11.2: a dish that belongs to a user, and a name
/// the shared catalogue already has. Neither may reach the database.
/// </summary>
public class AdminFoodEditTests
{
    private static async Task<UseCaseError?> Edit(string? owner, bool taken)
    {
        var foods = Stub.Of<IAdminFoodRepository>((m, _) => m switch
        {
            nameof(IAdminFoodRepository.FindAsync) => Task.FromResult<Foods?>(
                new Foods { Id = "f1", Name = "Cũ", OwnerId = owner }),
            nameof(IAdminFoodRepository.FindCategoryAsync)
                => Task.FromResult<FoodCategories?>(
                    new FoodCategories { Id = "c1", Name = "Cơm" }),
            nameof(IAdminFoodRepository.SharedNameTakenAsync)
                => Task.FromResult(taken),
            _ => throw new NotSupportedException(m),
        });
        var answer = await new EditCatalogueFood(
            foods, Stub.Of<IUnitOfWork>((m, _) => throw new NotSupportedException(m)), NullLogger<EditCatalogueFood>.Instance)
            .HandleAsync("admin", "f1", new AdminFoodUpdateRequest
            {
                Name = "Mới", CategoryId = "c1", DishRole = "main",
                ServingSizeG = 100, IsActive = true,
                Nutrition = new() { Calories = 100 },
            }, default);
        return answer.Error;
    }

    [Fact]
    public async Task Somebodys_own_dish_is_not_the_administrators_to_edit()
        => Assert.Equal(403, (await Edit("u9", taken: false))!.Status);

    [Fact]
    public async Task Renaming_onto_another_shared_dish_is_a_409()
        => Assert.Equal(409, (await Edit(null, taken: true))!.Status);
}

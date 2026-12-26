using Api.Catalogue;
using Api.Diary;
using Api.Entities;

namespace Api.Tests;

/// <summary>
/// What a diary line reports about its rating — specification §7.7.1.
///
/// <para>Two fields answer two different questions, and the screen draws
/// both. <c>hasFeedback</c> says the dish has been rated at all;
/// <c>rating</c> says with how many stars. The second one is new, and it
/// exists because of a bug worth stating plainly: the app used to receive
/// only the first, stand a sentinel of <c>-1</c> in the stars' place, and
/// render it as five EMPTY stars. A dish the user had just rated looked
/// exactly like one they had never touched, and nothing anywhere went
/// red — the diary was simply wrong on screen.</para>
///
/// <para><see cref="DiaryView"/> is pure: dictionaries in, DTO out, no
/// database and no clock. So the whole rule is testable here, and the half
/// that needs MySQL is <c>tools/smoke/smoke_backend.py</c>.</para>
/// </summary>
public class DiaryViewTests
{
    private const string Food = "f1";
    private static readonly DateTime Ate = new(2026, 11, 25, 8, 0, 0);

    private static DiaryView View(
        Dictionary<string, (DateTime At, int Rating)>? rated = null)
        => new(
            new Dictionary<string, FoodCard>
            {
                [Food] = new()
                {
                    Id = Food,
                    Name = "Phở bò",
                    CategoryName = "Món nước",
                    DishRole = "main",
                    CaloriesKcal = 420m,
                    ServingSizeG = 300,
                },
            },
            new Dictionary<string, FoodNutrition>
            {
                [Food] = new()
                {
                    FoodId = Food,
                    ServingSizeG = 300,
                    CaloriesKcal = 420m,
                },
            },
            [],
            rated ?? []);

    private static FoodDiary Row() => new()
    {
        Id = "d1",
        FoodId = Food,
        MealType = "breakfast",
        AteOn = DateOnly.FromDateTime(Ate),
        PortionMultiplier = 1m,
        CreatedAt = Ate,
    };

    [Fact]
    public void A_dish_never_rated_reports_no_stars()
    {
        var entry = View().Entry(Row());

        Assert.False(entry.HasFeedback);
        Assert.Null(entry.Rating);
        Assert.True(entry.Editable);
    }

    [Fact]
    public void A_rated_dish_reports_the_stars_it_was_given()
    {
        var entry = View(new()
        {
            [Food] = (Ate.AddMinutes(5), 4),
        }).Entry(Row());

        Assert.True(entry.HasFeedback);
        Assert.Equal(4, entry.Rating);
        // Rated after the line was written, so the line is locked: §7.7.3
        // and §7.7.4 would both refuse it.
        Assert.False(entry.Editable);
    }

    /// <summary>
    /// Rating the same dish again writes a NEW row rather than overwriting,
    /// because taste changes (§7.8.1). The newest is the answer the person
    /// would give today, so that is the one the diary shows.
    /// </summary>
    [Fact]
    public void The_newest_rating_is_the_one_reported()
    {
        var entry = View(new()
        {
            [Food] = (Ate.AddDays(3), 2),
        }).Entry(Row());

        Assert.Equal(2, entry.Rating);
    }

    /// <summary>
    /// A rating from before this line does not lock it — someone who rated
    /// a dish last week, eats it again today and taps "eaten" by mistake
    /// must still be able to undo today's tap.
    ///
    /// <para>The stars still show. Both fields are about the DISH, not
    /// about this sitting, which is the same thing <c>hasFeedback</c> has
    /// always meant and what §7.5.2's <c>myFeedback</c> reports.</para>
    /// </summary>
    [Fact]
    public void An_older_rating_shows_its_stars_without_locking_the_line()
    {
        var entry = View(new()
        {
            [Food] = (Ate.AddDays(-7), 5),
        }).Entry(Row());

        Assert.True(entry.HasFeedback);
        Assert.Equal(5, entry.Rating);
        Assert.True(entry.Editable);
    }
}

using Api.Catalogue;
using Api.Entities;
using Api.Nutrition;
using Api.Planning;

namespace Api.Diary;

/// <summary>
/// The gathered facts, ready to answer for any row that was passed in.
/// </summary>
public sealed class DiaryView(
        Dictionary<string, FoodCard> cards,
        Dictionary<string, FoodNutrition> nutrition,
        HashSet<(DateOnly, string, string)> planned,
        Dictionary<string, (DateTime At, int Rating)> rated)
    {
        public decimal? Calories(FoodDiary row)
            => nutrition.TryGetValue(row.FoodId, out var n)
                ? n.CaloriesKcal * row.PortionMultiplier
                : null;

        public DiaryEntryDto Entry(FoodDiary row)
        {
            var serving = nutrition.TryGetValue(row.FoodId, out var n)
                ? (int)Math.Round(
                    n.ServingSizeG * row.PortionMultiplier,
                    MidpointRounding.AwayFromZero)
                : 0;

            var hasRating = rated.TryGetValue(row.FoodId, out var latest);

            return new DiaryEntryDto
            {
                // The stars themselves, not just that there are some. The
                // diary screen draws them, and without this it could only
                // tell rated from unrated — which it used to show as five
                // empty stars, indistinguishable from never rated.
                Rating = hasRating ? latest.Rating : null,
                Id = row.Id,
                Food = MealPlanFigures.Brief(row.FoodId, cards),
                MealType = row.MealType,
                ServingSizeG = serving,
                ActualCaloriesKcal = Figures.Round2(Calories(row) ?? 0m),
                FromMealPlan = planned.Contains(
                    (row.AteOn, row.MealType, row.FoodId)),
                HasFeedback = hasRating,
                Editable = !(hasRating && latest.At >= row.CreatedAt),
                CreatedAt = row.CreatedAt,
            };
        }
    }

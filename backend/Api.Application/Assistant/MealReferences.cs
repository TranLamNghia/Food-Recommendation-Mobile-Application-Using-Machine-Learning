using System.Globalization;
using System.Text;
using Api.Diary;
using Api.Planning;
using Api.Time;

namespace Api.Assistant;

/// <summary>
/// One dish the user can be talking about.
/// </summary>
/// <param name="Ref">
/// <c>m1</c>, <c>m2</c>… — valid for this one request. The model sees these
/// instead of food ids, so an id it makes up matches nothing.
/// </param>
/// <param name="PlanItemId">
/// Set when the dish is only planned: the user has <b>not</b> said they ate
/// it. <c>null</c> when it is in the diary.
/// </param>
public sealed record MealReference(
    string Ref,
    string FoodId,
    string FoodName,
    DateOnly Date,
    string MealType,
    string? PlanItemId)
{
    public bool IsEaten => PlanItemId is null;
}

/// <summary>
/// The dishes a rating can point at: a week of the diary, and what was
/// planned today and yesterday but never logged.
/// </summary>
public sealed class MealReferences(ListDiary diary, GetPlanByDate plans)
{
    public const int DiaryDays = 7;

    public async Task<IReadOnlyList<MealReference>> ReadAsync(
        string uid, CancellationToken ct)
    {
        var today = Clock.Today;
        var found = new List<MealReference>();

        var eaten = await diary.HandleAsync(
            uid, today.AddDays(1 - DiaryDays), today, mealType: null, ct);
        foreach (var day in eaten.Value?.Days ?? [])
        {
            found.AddRange(day.Entries.Select(e => new MealReference(
                "", e.Food.Id, e.Food.Name, day.Date, e.MealType, null)));
        }

        foreach (var date in new[] { today, today.AddDays(-1) })
        {
            // Never generates: listening to a sentence must not create a
            // plan. A day without one is simply skipped.
            var plan = await plans.HandleAsync(
                uid, date, autoGenerate: false, ct);
            foreach (var meal in plan.Value?.Meals ?? [])
            {
                found.AddRange(meal.Items
                    .Where(i => i.Status != MealItemStatus.Replaced)
                    .Where(i => !found.Any(f =>
                        f.IsEaten && f.FoodId == i.Food.Id && f.Date == date
                        && f.MealType == meal.MealType))
                    .Select(i => new MealReference(
                        "", i.Food.Id, i.Food.Name, date, meal.MealType, i.Id))
                    .ToList());
            }
        }

        return found
            .OrderByDescending(f => f.Date)
            .Select((f, i) => f with { Ref = $"m{i + 1}" })
            .ToList();
    }

    /// <summary>
    /// The dishes a rating is about, from what the model picked and what
    /// the user called it.
    /// </summary>
    ///
    /// <remarks>
    /// <para>The model is told to return every match and does not always:
    /// asked for "phở" with Phở bò and Phở gà both listed, the smaller model
    /// picked Phở bò alone. A rating cannot be taken back, so <b>when the
    /// user named a dish, the name decides which dishes are meant</b> and
    /// the model's pick only decides which sitting. A name that fits several
    /// brings them all in and the user is asked; a name that fits none means
    /// none, whatever the model picked.</para>
    ///
    /// <para>Only words that are in <paramref name="sentence"/> count as
    /// naming a dish. For "trưa nay ăn ngon", with two dishes at lunch, the
    /// same model picked one of them: with nothing named, every dish of that
    /// sitting is meant, and again the user is asked.</para>
    ///
    /// <para>Then eaten beats planned. "Món sáng nay", from someone with one
    /// logged breakfast dish and one they skipped, means the one they
    /// logged.</para>
    /// </remarks>
    public static IReadOnlyList<MealReference> Resolve(
        IReadOnlyList<MealReference> known,
        IReadOnlyCollection<string> refs,
        string? foodName,
        string sentence)
    {
        var picked = known.Where(m => refs.Contains(m.Ref)).ToList();

        var spoken = Words(sentence).Select(Fold).ToHashSet();
        var said = Words(foodName)
            .Where(w => !Generic.Contains(w) && spoken.Contains(Fold(w)))
            .ToList();
        if (said.Count > 0)
        {
            var named = known
                .Where(m => Words(m.FoodName).SequenceEqual(said))
                .ToList();
            if (named.Count == 0)
            {
                // Without tone marks, in any order: "com suon" and "cơm
                // sườn" both mean Cơm tấm sườn.
                var plain = said.Select(Fold).ToList();
                named = known
                    .Where(m => plain.All(
                        Words(m.FoodName).Select(Fold).Contains))
                    .ToList();
            }

            var sitting = picked
                .Where(p => named.Any(n => n.FoodId == p.FoodId))
                .ToList();
            var oneDish = named.Select(n => n.FoodId).Distinct().Count() == 1;
            return EatenFirst(oneDish && sitting.Count > 0 ? sitting : named);
        }

        // What was picked stays in even when only planned: dropping it for a
        // neighbour that was eaten could rate a dish nobody mentioned.
        var meals = picked.Select(p => (p.Date, p.MealType)).ToHashSet();
        return EatenFirst(picked)
            .Union(EatenFirst(known
                .Where(m => meals.Contains((m.Date, m.MealType))).ToList()))
            .ToList();
    }

    private static List<MealReference> EatenFirst(List<MealReference> found)
        => found.Any(m => m.IsEaten)
            ? found.Where(m => m.IsEaten).ToList()
            : found;

    /// <summary>
    /// Words that point at a sitting rather than name a dish, for when the
    /// model puts "món sáng nay" where a name belongs.
    /// </summary>
    private static readonly HashSet<string> Generic =
    [
        "món", "ăn", "bữa", "sáng", "trưa", "chiều", "tối", "phụ",
        "hôm", "nay", "qua", "kia", "này", "đó", "vừa", "rồi",
    ];

    private static string[] Words(string? text)
        => (text ?? string.Empty)
            .Normalize(NormalizationForm.FormC)
            .ToLower(CultureInfo.InvariantCulture)
            .Split([' ', ',', '.', '-', '(', ')', '?', '!'],
                   StringSplitOptions.RemoveEmptyEntries);

    private static string Fold(string word)
        => string.Concat(word
            .Replace('đ', 'd')
            .Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c)
                != UnicodeCategory.NonSpacingMark));
}

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Api.Abstractions;
using Api.Assistant;
using Api.Auth;
using Api.Diary;
using Api.Entities;
using Api.Feedback;
using Api.Http;
using Api.Ml;
using Api.Planning;
using Api.Profile;
using Api.Time;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

/// <summary>
/// The assistant of specification §7.12 with the model replaced by a script.
///
/// <para>What the model gets right is measured elsewhere, against the real
/// one. These tests are about what happens when it is WRONG, or when the
/// same request arrives twice: a rating cannot be taken back, so neither may
/// write one the user did not ask for.</para>
/// </summary>
public class AssistantTests
{
    private const string Uid = "user-1";
    private static readonly string Request = Guid.NewGuid().ToString();
    private static readonly DateOnly Today = Clock.Today;

    // ── Which dish is meant ──────────────────────────────────────────────

    private static readonly MealReference[] Known =
    [
        new("m1", "pho-bo", "Phở bò", Today, "breakfast", null),
        new("m2", "com-tam", "Cơm tấm sườn", Today, "lunch", "item-2"),
        new("m3", "pho-ga", "Phở gà", Today.AddDays(-1), "dinner", null),
        new("m4", "canh", "Canh chua cá lóc", Today, "lunch", null),
        new("m5", "ca-kho", "Cá kho", Today.AddDays(-2), "dinner", null),
        new("m6", "rau", "Rau muống xào", Today.AddDays(-2), "dinner", null),
    ];

    [Theory]
    // The model's real mistake: "phở" fits two dishes and it named one.
    [InlineData("m1", "phở", "pho-bo,pho-ga")]
    [InlineData("m1", "món phở", "pho-bo,pho-ga")]
    // The other real one: a dish that is not there, and it named one anyway.
    [InlineData("m1", "gỏi cuốn", "")]
    [InlineData("m1,m2,m3,m4", "gỏi cuốn", "")]
    // It read the name and returned no ref.
    [InlineData("", "Phở gà", "pho-ga")]
    [InlineData("", "com suon", "com-tam")]
    [InlineData("m1", "phở bò", "pho-bo")]
    // No name: every dish of that sitting. "Món sáng nay" is not a name.
    [InlineData("m1", null, "pho-bo")]
    [InlineData("m1", "món sáng nay", "pho-bo")]
    // Eaten beats planned.
    [InlineData("m2,m4", null, "canh")]
    // Except the one it picked, which may be what was meant.
    [InlineData("m2", null, "com-tam,canh")]
    // The third real one: one of two lunch dishes, for "trưa nay ăn ngon",
    // whether or not it also fills in a name nobody said.
    [InlineData("m5", null, "ca-kho,rau")]
    [InlineData("m5", "Cá kho", "ca-kho,rau", "Tối kia ăn ngon, bốn sao")]
    // Only what was said counts: a corrected mishearing still matches.
    [InlineData("m1", "Phở bò", "pho-bo", "chấm phở bồ bốn sao")]
    [InlineData("m1", "Phở bò", "pho-bo,pho-ga", "chấm phở bốn sao")]
    // Invented refs match nothing.
    [InlineData("m99,pho-bo", null, "")]
    public void The_dishes_meant(
        string refs, string? name, string expected, string? sentence = null)
    {
        var got = MealReferences.Resolve(
            Known, refs.Split(','), name, sentence ?? $"chấm {name} bốn sao");

        Assert.Equal(expected, string.Join(",", got.Select(m => m.FoodId)));
    }

    // ── Rating ───────────────────────────────────────────────────────────

    [Fact]
    public async Task A_dish_in_the_diary_is_rated_at_once()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var got = await w.Say(Request, Rate(4, "m1"));

        Assert.Equal(AssistantStatus.Completed, got.Status);
        Assert.Equal(4, Assert.Single(w.Ratings).Rating);
        Assert.False(got.Replayed);
    }

    [Fact]
    public async Task A_dish_only_planned_writes_nothing_until_confirmed()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var asked = await w.Say(Request, Rate(5, "m1"));

        Assert.Equal(AssistantStatus.ConfirmationRequired, asked.Status);
        Assert.Empty(w.Ratings);
        Assert.Empty(w.Diary);
        Assert.Equal(MealItemStatus.Suggested, w.Items.Single().Status);

        var done = await w.Confirm(asked.Confirmation!.Token);

        Assert.Equal(AssistantStatus.Completed, done.Value!.Status);
        Assert.Equal(5, Assert.Single(w.Ratings).Rating);
        Assert.Single(w.Diary);
        Assert.Equal(MealItemStatus.Eaten, w.Items.Single().Status);
    }

    [Theory]
    [InlineData("""{"meal_refs":["m1"]}""")]
    [InlineData("""{"meal_refs":["m1"],"rating":10}""")]
    [InlineData("""{"meal_refs":["m1"],"rating":0}""")]
    [InlineData("""{"meal_refs":["m1"],"rating":4.5}""")]
    [InlineData("""{"meal_refs":["m1"],"rating":"5"}""")]
    [InlineData("""{"meal_refs":"m1","rating":5}""")]
    [InlineData("""{}""")]
    public async Task Bad_arguments_ask_instead_of_writing(string args)
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var got = await w.Say(Request, Call("rate_food", args));

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Status);
        Assert.Empty(w.Ratings);
    }

    /// <summary>A rating with the dish named but no stars.</summary>
    private const string OnlyRef = "{\"meal_refs\":[\"m1\"]}";

    // ── What the answer points at ────────────────────────────────────────

    /// <summary>
    /// A finished rating offers "Mở nhật ký", and the diary opens one day at
    /// a time — so the answer has to say which day, and it is the day of the
    /// SITTING, not the day the stars were written: "tối qua ăn phở ngon,
    /// bốn sao" is stored today and belongs to yesterday.
    ///
    /// <para>This is the path most sentences take, and the one that was
    /// broken: a dish already in the diary is rated in a single step, with
    /// no confirmation at all, and until this field the day reached the
    /// client only inside a confirmation.</para>
    /// </summary>
    [Fact]
    public async Task A_rating_says_which_day_the_dish_was_eaten()
    {
        var ate = Today.AddDays(-2);
        var w = new World().Eaten("pho-bo", "Phở bò", ate);

        var got = await w.Say(Request, Rate(4, "m1"));

        Assert.Equal(AssistantStatus.Completed, got.Status);
        Assert.Null(got.Confirmation);
        Assert.Equal(ate, got.Rating!.Date);
    }

    /// <summary>
    /// The confirmed path reports the same day the question named out loud
    /// — "bạn đã ăn món này trong bữa trưa hôm nay chưa?" — which is the day
    /// the diary line was written for.
    /// </summary>
    [Fact]
    public async Task A_confirmed_rating_says_the_day_it_asked_about()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var asked = await w.Say(Request, Rate(5, "m1"));

        var done = await w.Confirm(asked.Confirmation!.Token);

        Assert.Equal(asked.Confirmation!.Date, done.Value!.Rating!.Date);
        Assert.Equal(Today, done.Value!.Rating!.Date);
    }

    /// <summary>
    /// A repeated request carries no day, on purpose: it is answered from
    /// the stored rating row, which knows the dish and not the sitting, and
    /// before the week of meals has been read. Filling it in would put a
    /// diary query on every retry for the sake of a shortcut button — and
    /// the retry that really happens, the one right after confirming, is
    /// covered by the client, which still holds the confirmation it showed.
    /// </summary>
    [Fact]
    public async Task A_repeated_rating_carries_no_day()
    {
        var w = new World().Eaten("pho-bo", "Phở bò", Today.AddDays(-1));

        var first = await w.Say(Request, Rate(4, "m1"));
        var again = await w.Say(Request, Rate(4, "m1"));

        Assert.Equal(Today.AddDays(-1), first.Rating!.Date);
        Assert.True(again.Replayed);
        Assert.Null(again.Rating!.Date);
        Assert.Single(w.Ratings);
    }

    /// <summary>
    /// Every answer names the function that produced it. The app reads
    /// nothing else to work out where an answer points — a rating ends at
    /// the diary, a plan at the menu — so a missing or wrong name is a
    /// button to the wrong screen, or no button at all.
    /// </summary>
    [Fact]
    public async Task Each_answer_names_the_function_that_made_it()
    {
        var w = new World()
            .Eaten("pho-bo", "Phở bò")
            .Planned("com-tam", "Cơm tấm sườn", "item-2");

        var meals = await w.Say(Request, Call("get_recent_meals", "{}"));
        Assert.Equal(AssistantFunctions.GetRecentMeals, meals.Intent);

        var plan = await w.Say(
            Guid.NewGuid().ToString(), Call("get_recommendations", "{}"));
        Assert.Equal(AssistantFunctions.GetRecommendations, plan.Intent);

        // The planned dish, which asks before it writes: the question and
        // the answer both belong to the same function.
        var asked = await w.Say(Guid.NewGuid().ToString(), Rate(5, "m2"));
        Assert.Equal(AssistantStatus.ConfirmationRequired, asked.Status);
        Assert.Equal(AssistantFunctions.RateFoodName, asked.Intent);

        var done = await w.Confirm(asked.Confirmation!.Token);
        Assert.Equal(AssistantFunctions.RateFoodName, done.Value!.Intent);
    }

    /// <summary>
    /// A question back names its function too. No "Mở…" button is offered
    /// while one is open — nothing has been written yet — but the name is
    /// what says this is a half-finished rating and not a lookup.
    /// </summary>
    [Fact]
    public async Task A_question_names_the_function_it_is_about()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");

        var got = await w.Say(Request, Call("rate_food", OnlyRef));

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Status);
        Assert.Equal(AssistantFunctions.RateFoodName, got.Intent);
    }

    /// <summary>
    /// And an answer that ran no function names none — which is how the app
    /// knows there is nowhere to go, instead of guessing a screen from the
    /// words.
    /// </summary>
    [Fact]
    public async Task An_answer_that_ran_nothing_names_no_function()
    {
        var w = new World();

        var unsupported = await w.Say(Request, Call("delete_everything", "{}"));
        Assert.Equal(AssistantStatus.Unsupported, unsupported.Status);
        Assert.Null(unsupported.Intent);

        // Two at once is refused before either runs, so there is no one
        // function for the answer to be about.
        var both = await w.Say(
            Guid.NewGuid().ToString(),
            Call("get_recent_meals", "{}"),
            Call("get_recommendations", "{}"));
        Assert.Equal(AssistantStatus.ClarificationRequired, both.Status);
        Assert.Null(both.Intent);
    }

    // ── Đánh dấu cả bữa đã ăn ────────────────────────────────────────────

    private static AssistantCall Mark(params string[] meals)
        => Call("mark_meal_eaten", JsonSerializer.Serialize(
            new { meal_types = meals }));

    private static AssistantCall Unmark(params string[] meals)
        => Call("unmark_meal", JsonSerializer.Serialize(
            new { meal_types = meals }));

    /// <summary>
    /// §B of docs/VOICE_AGENT_FUNCTIONS.md: the question READS OUT every dish
    /// it is about to write. "Đánh dấu bữa sáng nhé?" would hide which dishes
    /// are being claimed as eaten, and a wrong one becomes a preference
    /// signal nobody thinks to check.
    /// </summary>
    [Fact]
    public async Task Marking_a_meal_names_every_dish_before_writing()
    {
        var w = new World()
            .Planned("pho-bo", "Phở bò", "i1", "breakfast")
            .Planned("trung", "Trứng ốp la", "i2", "breakfast");

        var asked = await w.Say(Request, Mark("breakfast"));

        Assert.Equal(AssistantStatus.ConfirmationRequired, asked.Status);
        Assert.Equal(AssistantFunctions.MarkMealEaten, asked.Intent);
        Assert.Contains("Phở bò", asked.Message);
        Assert.Contains("Trứng ốp la", asked.Message);
        // Nothing written yet.
        Assert.Empty(w.Diary);
        Assert.All(w.Items, i => Assert.Equal(MealItemStatus.Suggested, i.Status));
    }

    /// <summary>
    /// Confirming writes both halves: the plan row turns `eaten` and §7.6.6
    /// puts the line in the diary, so the user does not enter it twice.
    /// </summary>
    [Fact]
    public async Task Confirming_marks_the_dishes_and_fills_the_diary()
    {
        var w = new World()
            .Planned("pho-bo", "Phở bò", "i1", "breakfast")
            .Planned("trung", "Trứng ốp la", "i2", "breakfast");
        var asked = await w.Say(Request, Mark("breakfast"));

        var done = await w.Confirm(asked.Confirmation!.Token);

        Assert.Equal(AssistantStatus.Completed, done.Value!.Status);
        Assert.Equal(2, w.Diary.Count);
        Assert.All(w.Items, i => Assert.Equal(MealItemStatus.Eaten, i.Status));
        Assert.Equal(Today, done.Value!.Marked!.Date);
        Assert.Equal(["pho-bo", "trung"], done.Value!.Marked!.FoodIds);
    }

    /// <summary>One sentence, several meals — one question, one answer.</summary>
    [Fact]
    public async Task Several_meals_in_one_sentence()
    {
        var w = new World()
            .Planned("pho-bo", "Phở bò", "i1", "breakfast")
            .Planned("com-tam", "Cơm tấm", "i2", "lunch")
            .Planned("ca-kho", "Cá kho", "i3", "dinner");

        var asked = await w.Say(Request, Mark("breakfast", "lunch"));
        var done = await w.Confirm(asked.Confirmation!.Token);

        Assert.Contains("Phở bò", asked.Message);
        Assert.Contains("Cơm tấm", asked.Message);
        Assert.DoesNotContain("Cá kho", asked.Message);
        Assert.Equal(2, w.Diary.Count);
        // Dinner was never named, so it is untouched.
        Assert.Equal(MealItemStatus.Suggested,
                     w.Items.Single(i => i.Id == "i3").Status);
        Assert.Equal(["breakfast", "lunch"], done.Value!.Marked!.MealTypes);
    }

    /// <summary>
    /// A meal with nothing left to mark is answered, not refused — §B says
    /// to say so plainly. Nothing is written and no confirmation is asked.
    /// </summary>
    [Fact]
    public async Task A_meal_with_nothing_to_mark_says_so()
    {
        var w = new World().Planned("com-tam", "Cơm tấm", "i1", "lunch");

        var got = await w.Say(Request, Mark("dinner"));

        Assert.Equal(AssistantStatus.Completed, got.Status);
        Assert.Null(got.Confirmation);
        Assert.Contains("Bữa tối", got.Message);
        Assert.Empty(w.Diary);
    }

    /// <summary>
    /// §B: only today. A day the model read out of a sentence, written as
    /// "đã ăn", is a preference signal on the wrong day — and the plan screen
    /// can still mark any day with the date on screen.
    /// </summary>
    [Fact]
    public async Task Only_today_can_be_marked()
    {
        var w = new World().Planned("pho-bo", "Phở bò", "i1", "breakfast");
        var horn = Today.AddDays(-1).ToString("yyyy-MM-dd");

        var got = await w.Say(Request, Call(
            "mark_meal_eaten",
            JsonSerializer.Serialize(
                new { meal_types = new[] { "breakfast" }, date = horn })));

        Assert.Equal(AssistantStatus.Unsupported, got.Status);
        Assert.Equal(AssistantFunctions.MarkMealEaten, got.Intent);
        Assert.Empty(w.Diary);
        Assert.Equal(MealItemStatus.Suggested, w.Items.Single().Status);
    }

    /// <summary>
    /// Undo does NOT go through the status column: `ClientSettable` refuses
    /// `suggested`. Deleting the diary line is what hands the dish back, and
    /// `DeleteDiaryEntry` does that itself.
    /// </summary>
    [Fact]
    public async Task Unmarking_returns_the_dishes_to_the_plan()
    {
        var w = new World()
            .Planned("pho-bo", "Phở bò", "i1", "breakfast");
        var asked = await w.Say(Request, Mark("breakfast"));
        await w.Confirm(asked.Confirmation!.Token);
        Assert.Single(w.Diary);

        var back = await w.Say(Guid.NewGuid().ToString(), Unmark("breakfast"));
        Assert.Equal(AssistantStatus.ConfirmationRequired, back.Status);
        Assert.Equal(AssistantFunctions.UnmarkMeal, back.Intent);
        Assert.Contains("Phở bò", back.Message);

        var done = await w.Confirm(back.Confirmation!.Token);

        Assert.Equal(AssistantStatus.Completed, done.Value!.Status);
        Assert.Empty(w.Diary);
        Assert.Equal(MealItemStatus.Suggested, w.Items.Single().Status);
        Assert.True(done.Value!.Marked!.Unmarked);
    }

    /// <summary>
    /// Saying it twice is not an error. The second confirmation finds every
    /// row already `eaten` and writes nothing — which is what makes a lost
    /// reply safe to retry.
    /// </summary>
    [Fact]
    public async Task Confirming_the_same_mark_twice_writes_once()
    {
        var w = new World().Planned("pho-bo", "Phở bò", "i1", "breakfast");
        var asked = await w.Say(Request, Mark("breakfast"));

        var first = await w.Confirm(asked.Confirmation!.Token);
        var again = await w.Confirm(asked.Confirmation!.Token);

        Assert.Equal(AssistantStatus.Completed, first.Value!.Status);
        Assert.Equal(AssistantStatus.Completed, again.Value!.Status);
        Assert.Single(w.Diary);
        Assert.Empty(again.Value!.Marked!.FoodNames);
    }

    /// <summary>A mark token is not a rating token, and cannot act as one.</summary>
    [Fact]
    public async Task A_mark_token_cannot_be_replayed_as_a_rating()
    {
        var w = new World().Planned("pho-bo", "Phở bò", "i1", "breakfast");
        var asked = await w.Say(Request, Mark("breakfast"));

        await w.Confirm(asked.Confirmation!.Token);

        Assert.Empty(w.Ratings);
    }

    /// <summary>No meal named at all is a question back, not a guess.</summary>
    [Fact]
    public async Task No_meal_named_is_asked_about()
    {
        var w = new World().Planned("pho-bo", "Phở bò", "i1", "breakfast");

        var got = await w.Say(Request, Mark());

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Status);
        Assert.Equal(AssistantFunctions.MarkMealEaten, got.Intent);
        Assert.Empty(w.Diary);
    }

    // ── Answering the assistant's own question ───────────────────────────

    /// <summary>
    /// Measured on a live run: the assistant asked "bạn muốn đánh giá món
    /// nào?", the user said one dish name, and the model read the bare name
    /// as <c>get_recent_meals</c> — answering that the dish had been eaten.
    /// True, and not what was asked. A name on its own carries no sign of
    /// being about a rating, so the question has to travel with it.
    /// </summary>
    [Fact]
    public async Task A_dish_name_answers_the_question_that_was_asked()
    {
        var w = new World().Eaten("pho-bo", "Phở bò").Eaten("com-tam", "Cơm tấm");
        var asked = await w.Say(Request, Rate(4, "m1", "m2"));
        Assert.Equal(AssistantStatus.ClarificationRequired, asked.Status);
        Assert.NotNull(asked.ContextToken);

        var before = w.ModelCalls;
        var got = await w.Answer(
            Guid.NewGuid().ToString(), "Phở bò", asked.ContextToken);

        Assert.Null(got.Error);
        Assert.Equal(before, w.ModelCalls);
    }

    /// <summary>
    /// The dish was settled and the stars were missing, so the dish rides
    /// along in the token and a bare number finishes the job.
    /// </summary>
    [Fact]
    public async Task A_bare_number_finishes_a_rating()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var asked = await w.Say(Request, Call("rate_food", OnlyRef));
        Assert.Equal(AssistantStatus.ClarificationRequired, asked.Status);

        var before = w.ModelCalls;
        var got = await w.Answer(
            Guid.NewGuid().ToString(), "4 sao", asked.ContextToken);

        Assert.Null(got.Error);
        Assert.Equal(before, w.ModelCalls);
        Assert.Equal(4, Assert.Single(w.Ratings).Rating);
    }

    /// <summary>
    /// Changing the subject has to work. A sentence that does not fit the
    /// question goes to the model as if nothing had been asked — otherwise
    /// one clarification traps the user in it.
    /// </summary>
    [Fact]
    public async Task A_sentence_that_does_not_fit_goes_to_the_model()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var asked = await w.Say(Request, Call("rate_food", OnlyRef));

        var before = w.ModelCalls;
        var got = await w.Answer(
            Guid.NewGuid().ToString(),
            "hôm nay tôi ăn bao nhiêu calo", asked.ContextToken);

        Assert.Equal(before + 1, w.ModelCalls);
        Assert.Empty(w.Ratings);
        Assert.Null(got.Error);
    }

    /// <summary>
    /// A context token is a statement about a question, not a licence. One
    /// signed for another account is ignored, and the sentence takes the
    /// ordinary path.
    /// </summary>
    [Fact]
    public async Task A_context_from_another_account_is_ignored()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var asked = await w.Say(Request, Call("rate_food", OnlyRef));

        var before = w.ModelCalls;
        var got = await w.Run().HandleAsync("someone-else", new TextCommandRequest
        {
            RequestId = Guid.NewGuid().ToString(),
            Text = "4 sao",
            ContextToken = asked.ContextToken,
        }, default);

        Assert.Equal(before + 1, w.ModelCalls);
        Assert.Empty(w.Ratings);
        Assert.Null(got.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("rac")]
    [InlineData("a.b")]
    public async Task A_forged_context_is_ignored(string token)
    {
        var w = new World().Eaten("pho-bo", "Phở bò");

        var got = await w.Answer(Guid.NewGuid().ToString(), "4 sao", token);

        Assert.Equal(1, w.ModelCalls);
        Assert.Null(got.Error);
    }

    [Fact]
    public async Task Several_dishes_are_offered_and_none_is_rated()
    {
        var w = new World().Eaten("pho-bo", "Phở bò").Eaten("pho-ga", "Phở gà");
        var got = await w.Say(Request, Rate(4, "m1", "m2"));

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Status);
        Assert.Equal(2, got.Options!.Count);
        Assert.Empty(w.Ratings);
    }

    [Fact]
    public async Task Two_functions_at_once_carry_out_neither()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        var got = await w.Say(Request, Rate(4, "m1"), Rate(5, "m1"));

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Status);
        Assert.Empty(w.Ratings);
    }

    [Fact]
    public async Task No_function_and_an_undeclared_one_are_both_unsupported()
    {
        var w = new World();
        Assert.Equal(AssistantStatus.Unsupported, (await w.Say(Request)).Status);
        Assert.Equal(AssistantStatus.Unsupported,
            (await w.Say(Request, Call("delete_account", "{}"))).Status);
    }

    // ── The same request twice, and a changed mind ───────────────────────

    [Fact]
    public async Task A_retry_repeats_the_first_answer_without_asking_the_model()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        await w.Say(Request, Rate(4, "m1"));

        // Were the model asked again, it would now say two stars.
        var again = await w.Say(Request.ToUpperInvariant(), Rate(2, "m1"));

        Assert.True(again.Replayed);
        Assert.Equal(4, again.Rating!.Rating);
        Assert.Single(w.Ratings);
        Assert.Equal(1, w.ModelCalls);
    }

    [Fact]
    public async Task A_new_request_for_the_same_dish_is_a_new_rating()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        await w.Say(Request, Rate(4, "m1"));
        await w.Say(Guid.NewGuid().ToString(), Rate(2, "m1"));

        Assert.Equal([4, 2], w.Ratings.Select(r => (int)r.Rating));
    }

    [Fact]
    public async Task Losing_the_race_returns_the_winner()
    {
        var w = new World().Eaten("pho-bo", "Phở bò");
        // The other request lands between this one's check and its write.
        w.BeforeSave = () => w.Ratings.Insert(0, new Feedbacks
        {
            Id = AssistantIds.Rating(Uid, Request),
            UserId = Uid, FoodId = "pho-bo", Rating = 4,
        });
        var got = await w.Say(Request, Rate(4, "m1"));

        Assert.True(got.Replayed);
        Assert.Single(w.Ratings);
    }

    [Fact]
    public async Task A_confirmation_replayed_writes_nothing_more()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var token = (await w.Say(Request, Rate(5, "m1"))).Confirmation!.Token;
        await w.Confirm(token);
        w.Time.Now += TimeSpan.FromHours(1);
        var again = await w.Confirm(token);

        // Even after it expired: the retry is told what happened.
        Assert.True(again.Value!.Replayed);
        Assert.Single(w.Ratings);
        Assert.Single(w.Diary);
    }

    // ── What a confirmation is tied to ───────────────────────────────────

    [Fact]
    public async Task An_expired_confirmation_is_refused()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var token = (await w.Say(Request, Rate(5, "m1"))).Confirmation!.Token;
        w.Time.Now += ConfirmationTokens.Lifetime;

        await w.Refuses(token);
    }

    [Fact]
    public async Task Another_users_confirmation_is_refused()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var token = (await w.Say(Request, Rate(5, "m1"))).Confirmation!.Token;

        await w.Refuses(token, uid: "user-2");
    }

    [Fact]
    public async Task A_confirmation_for_a_dish_since_swapped_is_refused()
    {
        var w = new World().Planned("com-tam", "Cơm tấm sườn", "item-2");
        var token = (await w.Say(Request, Rate(5, "m1"))).Confirmation!.Token;
        w.Items.Single().Status = MealItemStatus.Replaced;

        await w.Refuses(token);
    }

    [Fact]
    public void Changing_any_part_of_a_token_breaks_it()
    {
        var tokens = new ConfirmationTokens(Jwt("a"), new FixedTime());
        var (token, _) = tokens.Issue(new(Uid, Request, "item-2", "com-tam", 3));
        var parts = token.Split('.');
        var more = Encoding.UTF8.GetString(Decode(parts[0]))
            .Replace("\"Rating\":3", "\"Rating\":5");
        Assert.Contains("\"Rating\":5", more);

        Assert.NotNull(tokens.Read(token));
        Assert.Null(tokens.Read(Encode(more) + "." + parts[1]));
        Assert.Null(tokens.Read(parts[0] + "."));
        Assert.Null(tokens.Read(parts[0]));
        Assert.Null(tokens.Read("%%%.%%%"));
        Assert.Null(tokens.Read(""));
        // Signed by a server with a different key.
        Assert.Null(new ConfirmationTokens(Jwt("b"), new FixedTime()).Read(token));
    }

    // ── The request itself ───────────────────────────────────────────────

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("5f6c1f0e-3f0c-4d0e-9a55-0d3f4c0b7a11", "xin chào", "token")]
    [InlineData(null, "xin chào", null)]
    [InlineData("not-a-uuid", "xin chào", null)]
    public async Task A_malformed_request_is_refused_before_the_model(
        string? id, string? text, string? token)
    {
        var w = new World();
        var got = await w.Run().HandleAsync(Uid, new TextCommandRequest
        {
            RequestId = id, Text = text, ConfirmationToken = token,
        }, default);

        Assert.Equal(400, got.Error!.Status);
        Assert.Equal(0, w.ModelCalls);
    }

    [Fact]
    public async Task An_unreachable_model_is_a_503()
    {
        var w = new World { ModelDown = true };
        var got = await w.Run().HandleAsync(Uid, new TextCommandRequest
        {
            RequestId = Request, Text = "xin chào",
        }, default);

        Assert.Equal(503, got.Error!.Status);
        Assert.Equal(ErrorCode.AiUnavailable, got.Error.Code);
    }

    [Fact]
    public async Task There_is_no_limit_unless_one_is_configured()
    {
        var w = new World();
        for (var i = 0; i < 200; i++)
        {
            await w.Say(Guid.NewGuid().ToString());
        }
        Assert.Equal(200, w.ModelCalls);
    }

    [Fact]
    public async Task A_configured_limit_counts_only_calls_to_the_model()
    {
        var w = new World
        {
            Quota = new(new AssistantOptions { MaxCommands = 1 }),
        }.Planned("com-tam", "Cơm tấm sườn", "item-2");
        var token = (await w.Say(Request, Rate(5, "m1"))).Confirmation!.Token;

        var refused = await w.Run().HandleAsync(Uid, new TextCommandRequest
        {
            RequestId = Guid.NewGuid().ToString(), Text = "câu lệnh",
        }, default);
        Assert.Equal(429, refused.Error!.Status);
        Assert.Equal(ErrorCode.RateLimited, refused.Error.Code);
        Assert.Equal(1, w.ModelCalls);

        // Out of commands, but what was already asked can still be answered.
        Assert.Null((await w.Confirm(token)).Error);
        Assert.True((await w.Say(Request)).Replayed);
        // And another user has their own.
        Assert.True(w.Quota.TryTake("user-2"));
    }

    // ── Voice ────────────────────────────────────────────────────────────

    private static readonly byte[] Wav = [.. "RIFF0000WAVEfmt "u8];

    [Fact]
    public async Task A_spoken_rating_is_the_typed_one_plus_what_was_heard()
    {
        var w = new World { Heard = " Chấm phở bò bốn sao " }
            .Eaten("pho-bo", "Phở bò");
        var got = await w.Speak(Request, Wav, Rate(4, "m1"));

        Assert.Equal(4, got.Value!.Rating!.Rating);
        Assert.Equal("Chấm phở bò bốn sao", got.Value.Transcript);

        // Sent again: nothing is transcribed and nothing more is written.
        w.Heard = "Chấm phở bò hai sao";
        var again = await w.Speak(Request, Wav, Rate(2, "m1"));
        Assert.True(again.Value!.Replayed);
        Assert.Equal(1, w.SpeechCalls);
        Assert.Single(w.Ratings);
    }

    [Fact]
    public async Task Silence_asks_again_and_never_reaches_the_second_model()
    {
        var w = new World { Heard = "  " };
        var got = await w.Speak(Request, Wav);

        Assert.Equal(AssistantStatus.ClarificationRequired, got.Value!.Status);
        Assert.Equal(0, w.ModelCalls);
    }

    [Fact]
    public async Task Speech_that_cannot_be_transcribed_is_a_503()
    {
        var got = await new World { Heard = null }.Speak(Request, Wav);
        Assert.Equal(ErrorCode.AiUnavailable, got.Error!.Code);
    }

    [Fact]
    public async Task What_is_not_a_recording_is_refused_before_any_model()
    {
        var w = new World();
        byte[] large = [.. Wav, .. new byte[VoiceClip.MaxBytes]];
        foreach (var (id, clip) in new[]
        {
            (Request, Array.Empty<byte>()),
            (Request, "<html>not audio</html>"u8.ToArray()),
            (Request, large),
            ("not-a-uuid", Wav),
        })
        {
            Assert.Equal(400, (await w.Speak(id, clip)).Error!.Status);
        }
        Assert.Equal(0, w.SpeechCalls);
    }

    [Fact]
    public async Task A_spoken_command_uses_one_of_the_quota_not_two()
    {
        var w = new World
        {
            Heard = "xin chào",
            Quota = new(new AssistantOptions { MaxCommands = 1 }),
        };
        Assert.Null((await w.Speak(Request, Wav)).Error);
        Assert.Equal(429, (await w.Speak(Request, Wav)).Error!.Status);
        Assert.Equal(1, w.SpeechCalls);
    }

    [Theory]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"transcript\":\"chào\"}"}]}}]}""", "chào")]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"transcript\":\"\"}"}]}}]}""", "")]
    [InlineData("""{"candidates":[{"finishReason":"MAX_TOKENS","content":{"parts":[{"text":"{\"transcript\":\"chào\"}"}]}}]}""", null)]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"chào"}]}}]}""", null)]
    [InlineData("""{"candidates":[{"finishReason":"STOP"}]}""", null)]
    public async Task What_a_transcript_from_Vertex_means(string body, string? want)
        => Assert.Equal(want, await new VertexSpeechToText(
                Gemini(HttpStatusCode.OK, body), Options("p"),
                NullLogger<VertexSpeechToText>.Instance)
            .TranscribeAsync(Wav, "audio/wav", default));

    // ── Vertex AI ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"functionCall":{"name":"rate_food","args":{"rating":4}}}]}}]}""", 1)]
    // A finished answer in prose: no function fits.
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Xin chào"}]}}]}""", 0)]
    // Not finished, blocked, or not JSON: nothing was understood.
    [InlineData("""{"candidates":[{"finishReason":"MAX_TOKENS"}]}""", null)]
    [InlineData("""{"candidates":[{"finishReason":"MALFORMED_FUNCTION_CALL"}]}""", null)]
    [InlineData("""{"promptFeedback":{"blockReason":"SAFETY"}}""", null)]
    [InlineData("<html>", null)]
    public async Task What_an_answer_from_Vertex_means(string body, int? calls)
    {
        var got = await Vertex(HttpStatusCode.OK, body).ChooseAsync("x", default);
        Assert.Equal(calls, got?.Count);
    }

    [Fact]
    public async Task An_error_from_Vertex_or_no_configuration_is_no_answer()
    {
        Assert.Null(await Vertex(HttpStatusCode.TooManyRequests, "{}")
            .ChooseAsync("x", default));
        Assert.Null(await Vertex(HttpStatusCode.OK, "{}", project: "")
            .ChooseAsync("x", default));
    }

    [Fact]
    public void The_prompt_files_are_embedded_and_declare_what_is_implemented()
    {
        using var doc = JsonDocument.Parse(AssistantPrompt.Functions);
        Assert.Equal(
            [AssistantFunctions.GetRecentMeals, AssistantFunctions.RateFoodName,
             AssistantFunctions.GetRecommendations,
             AssistantFunctions.MarkMealEaten, AssistantFunctions.UnmarkMeal],
            doc.RootElement.EnumerateArray()
                .Select(f => f.GetProperty("name").GetString()!));
        Assert.NotEmpty(AssistantPrompt.Instructions);
    }

    [Fact]
    public void The_model_is_not_told_any_database_id()
    {
        var said = AssistantPrompt.UserMessage("chấm phở", Clock.Now, Known);
        Assert.Contains("Phở bò", said);
        Assert.DoesNotContain("pho-bo", said);
        Assert.DoesNotContain("item-2", said);
    }

    [Fact]
    public async Task A_refusal_for_lack_of_capacity_is_tried_once_more()
    {
        var reply = new Reply(HttpStatusCode.OK, """
            {"candidates":[{"finishReason":"STOP","content":{"parts":[
              {"functionCall":{"name":"get_recent_meals","args":{}}}]}}]}
            """) { Busy = 1 };
        Assert.Single((await Ask(reply))!);
        Assert.Equal(2, reply.Calls);

        reply = new Reply(HttpStatusCode.OK, "{}") { Busy = 9 };
        Assert.Null(await Ask(reply));
        Assert.Equal(2, reply.Calls);

        static Task<IReadOnlyList<AssistantCall>?> Ask(Reply reply)
            => new VertexAssistantModel(
                    new VertexGemini(new HttpClient(reply), Options("p"),
                        new NoAccess(), NullLogger<VertexGemini>.Instance),
                    Options("p"), NullLogger<VertexAssistantModel>.Instance)
                .ChooseAsync("x", default);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private static AssistantCall Call(string name, string args)
        => new(name, JsonDocument.Parse(args).RootElement);

    private static AssistantCall Rate(int stars, params string[] refs)
        => Call("rate_food", JsonSerializer.Serialize(
            new { meal_refs = refs, rating = stars }));

    private static JwtOptions Jwt(string fill)
        => new() { SigningKey = string.Concat(Enumerable.Repeat(fill, 48)) };

    private static byte[] Decode(string s)
        => Microsoft.IdentityModel.Tokens.Base64UrlEncoder.DecodeBytes(s);

    private static string Encode(string s)
        => Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(s);

    private static VertexAssistantModel Vertex(
        HttpStatusCode status, string body, string project = "p")
        => new(Gemini(status, body, project), Options(project),
            NullLogger<VertexAssistantModel>.Instance);

    private static AssistantOptions Options(string project)
        => new() { Model = "m", Project = project };

    private static VertexGemini Gemini(
        HttpStatusCode status, string body, string project = "p")
        => new(new HttpClient(new Reply(status, body)), Options(project),
            new NoAccess(), NullLogger<VertexGemini>.Instance);

    private sealed class Reply(HttpStatusCode status, string body)
        : HttpMessageHandler
    {
        /// <summary>How many requests are refused with 429 first.</summary>
        public int Busy;
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(
                Calls++ < Busy ? HttpStatusCode.TooManyRequests : status)
            {
                Content = new StringContent(body),
            });
    }

    private sealed class NoAccess : IGoogleAccess
    {
        public Task AuthorizeAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.CompletedTask;
    }

    private sealed class FixedTime : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 23, 6, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>
    /// One user's diary, plan and ratings in memory, behind the ports the
    /// real use cases read — so <c>RateFood</c> and <c>SetPlanItemStatus</c>
    /// under test are the real ones.
    /// </summary>
    private sealed class World : IAssistantModel, ISpeechToText, IRequestLock, IUnitOfWork,
        IUnitOfWorkTransaction, IFeedbackRepository
    {
        public readonly List<Feedbacks> Ratings = [];
        public readonly List<FoodDiary> Diary = [];
        public readonly List<MealPlanItems> Items = [];
        public readonly FixedTime Time = new();
        public Action? BeforeSave;
        public bool ModelDown;
        public int ModelCalls;
        public string? Heard = "";
        public int SpeechCalls;
        public AssistantQuota Quota = new(new AssistantOptions());

        private readonly Dictionary<string, string> _names = [];
        private readonly MealPlans _plan = new()
        {
            Id = "plan-1", UserId = Uid, PlanDate = Today,
        };
        private readonly List<Feedbacks> _pending = [];
        private IReadOnlyList<AssistantCall> _next = [];

        public World Eaten(string id, string name, DateOnly? on = null)
        {
            _names[id] = name;
            Diary.Add(new FoodDiary
            {
                Id = "line-" + id, UserId = Uid, FoodId = id,
                AteOn = on ?? Today, MealType = "breakfast",
            });
            return this;
        }

        public World Planned(string id, string name, string itemId,
                             string meal = "lunch")
        {
            _names[id] = name;
            Items.Add(new MealPlanItems
            {
                Id = itemId, MealPlanId = _plan.Id, FoodId = id,
                MealType = meal, Status = MealItemStatus.Suggested,
                PortionMultiplier = 1m,
            });
            return this;
        }

        public async Task<TextCommandResponse> Say(
            string requestId, params AssistantCall[] calls)
        {
            _next = calls;
            var got = await Run().HandleAsync(Uid, new TextCommandRequest
            {
                RequestId = requestId, Text = "câu lệnh",
            }, default);
            Assert.Null(got.Error);
            return got.Value!;
        }

        /// <summary>
        /// A sentence that answers a clarification. The tests assert on
        /// <see cref="ModelCalls"/>: resuming must not spend a model call,
        /// which is the whole reason the context is signed and sent back.
        /// </summary>
        public Task<UseCaseResult<TextCommandResponse>> Answer(
            string requestId, string text, string? contextToken)
            => Run().HandleAsync(Uid, new TextCommandRequest
            {
                RequestId = requestId, Text = text,
                ContextToken = contextToken,
            }, default);

        public Task<UseCaseResult<TextCommandResponse>> Confirm(
            string token, string uid = Uid)
            => Run().HandleAsync(
                uid, new TextCommandRequest { ConfirmationToken = token }, default);

        public async Task Refuses(string token, string uid = Uid)
        {
            var got = await Confirm(token, uid);
            Assert.Equal(ErrorCode.ConfirmationInvalid, got.Error!.Code);
            Assert.Empty(Ratings);
            Assert.Empty(Diary);
        }

        public Task<UseCaseResult<TextCommandResponse>> Speak(
            string requestId, byte[] clip, params AssistantCall[] calls)
        {
            _next = calls;
            var (functions, commands) = Build();
            return new RunVoiceCommand(this, Quota, functions, commands)
                .HandleAsync(Uid, requestId, clip, default);
        }

        public Task<string?> TranscribeAsync(
            byte[] clip, string mimeType, CancellationToken ct)
        {
            SpeechCalls++;
            return Task.FromResult(Heard);
        }

        public RunTextCommand Run() => Build().Commands;

        private (AssistantFunctions Functions, RunTextCommand Commands) Build()
        {
            var plans = Stub.Of<IMealPlanRepository>(Plans);
            var reader = Stub.Of<IFeedbackReader>(Reader);
            var diary = new ListDiary(Stub.Of<IDiaryViewReader>(View));
            var byDate = new GetPlanByDate(plans, new PlanBuilder(
                plans, this, Ml, NullLogger<PlanBuilder>.Instance));
            // One instance, shared: the clarification token the functions
            // issue is the one the orchestrator has to read back.
            var signer = new ConfirmationTokens(Jwt("k"), Time);
            var functions = new AssistantFunctions(
                    diary, byDate,
                    new RateFood(reader, this, this, Ml,
                        NullLogger<RateFood>.Instance),
                    new SetPlanItemStatus(plans, this,
                        NullLogger<SetPlanItemStatus>.Instance),
                    new DeleteDiaryEntry(
                        Stub.Of<IDiaryRepository>(Nhat), this,
                        NullLogger<DeleteDiaryEntry>.Instance),
                    plans, reader,
                    signer, this, this,
                    NullLogger<AssistantFunctions>.Instance);
            return (functions, new RunTextCommand(
                new MealReferences(diary, byDate), this, Quota, functions,
                signer, NullLogger<RunTextCommand>.Instance));
        }

        private static readonly IMlClient Ml = Stub.Of<IMlClient>((m, _) =>
            m == nameof(IMlClient.RebuildProfileAsync)
                ? Task.FromResult(MlResult<MlRebuildResponse>.Fail(
                    MlFailureKind.Disabled, null, null, "test"))
                : throw new NotSupportedException(m));

        private object? Plans(string method, object?[] a) => method switch
        {
            nameof(IMealPlanRepository.FindByDateAsync) => Task.FromResult(
                (DateOnly)a[1]! == Today && Items.Count > 0 ? _plan : null),
            nameof(IMealPlanRepository.FindAsync)
                => Task.FromResult<MealPlans?>(_plan),
            nameof(IMealPlanRepository.FindItemAsync) => Task.FromResult(
                Items.FirstOrDefault(i => i.Id == (string)a[0]!)),
            nameof(IMealPlanRepository.FindDiaryLineAsync) => Task.FromResult(
                Diary.FirstOrDefault(d => d.FoodId == (string)a[1]!)),
            nameof(IMealPlanRepository.AddDiaryLine)
                => Added((FoodDiary)a[0]!),
            // Grouped by meal, like the real builder: a test that marks
            // breakfast and lunch in one sentence cannot tell them apart if
            // every dish is returned under one heading.
            nameof(IMealPlanRepository.BuildAsync) => Task.FromResult(
                new MealPlanResponse
                {
                    Id = _plan.Id,
                    PlanDate = Today,
                    Meals = Items
                        .GroupBy(i => i.MealType)
                        .OrderBy(g => Array.IndexOf(Enums.MealType, g.Key))
                        .Select(g => new MealDto
                        {
                            MealType = g.Key,
                            Items = g.Select(i => new MealItemDto
                            {
                                Id = i.Id, Food = Brief(i.FoodId),
                                Status = i.Status,
                            }).ToList(),
                        })
                        .ToList(),
                }),
            _ => throw new NotSupportedException(method),
        };

        private object? Added(FoodDiary line)
        {
            Diary.Add(line);
            return null;
        }

        /// <summary>
        /// The diary behind `DeleteDiaryEntry`: undoing a mark deletes the
        /// line, and the use case itself hands the planned dish back.
        /// </summary>
        private object? Nhat(string method, object?[] a) => method switch
        {
            nameof(IDiaryRepository.FindAsync) => Task.FromResult(
                Diary.FirstOrDefault(d => d.Id == (string)a[0]!)),
            // Nothing is rated after the fact in these tests, so no line is
            // ever locked against deletion.
            nameof(IDiaryRepository.RatedAtOrAfterAsync)
                => Task.FromResult<DateTime?>(null),
            nameof(IDiaryRepository.PlannedEatenAsync) => Task.FromResult(
                Items.Where(i => i.FoodId == (string)a[3]!
                                 && i.MealType == (string)a[2]!
                                 && i.Status == MealItemStatus.Eaten)
                     .ToList()),
            nameof(IDiaryRepository.Remove) => Bo((FoodDiary)a[0]!),
            _ => throw new NotSupportedException(method),
        };

        private object? Bo(FoodDiary line)
        {
            Diary.Remove(line);
            return null;
        }

        private object? Reader(string method, object?[] a) => method switch
        {
            nameof(IFeedbackReader.FoodBriefAsync) => Task.FromResult(
                _names.TryGetValue((string)a[0]!, out var n)
                    ? ((string, string)?)((string)a[0]!, n) : null),
            nameof(IFeedbackReader.WasSuggestedAsync) => Task.FromResult(true),
            nameof(IFeedbackReader.WasEatenAsync) => Task.FromResult(
                Diary.Any(d => d.FoodId == (string)a[1]!)),
            nameof(IFeedbackReader.FindMineAsync) => Task.FromResult(
                Ratings.FirstOrDefault(r =>
                    r.UserId == (string)a[0]! && r.Id == (string)a[1]!)),
            _ => throw new NotSupportedException(method),
        };

        private object? View(string method, object?[] a) => method switch
        {
            // Grouped by the day the dish was eaten, like the real reader:
            // a diary that put every line on today would hide a rating that
            // reports the wrong day, which is exactly what is being checked.
            nameof(IDiaryViewReader.RangeAsync) => Task.FromResult(
                new FoodDiaryResponse
                {
                    Days = Diary
                        .GroupBy(d => d.AteOn)
                        .OrderByDescending(g => g.Key)
                        .Select(g => new DiaryDayDto
                        {
                            Date = g.Key,
                            Entries = g.Select(d => new DiaryEntryDto
                            {
                                Id = d.Id, Food = Brief(d.FoodId),
                                MealType = d.MealType,
                            }).ToList(),
                        })
                        .ToList(),
                }),
            _ => throw new NotSupportedException(method),
        };

        private FoodBriefDto Brief(string id)
            => new() { Id = id, Name = _names[id] };

        public Task<IReadOnlyList<AssistantCall>?> ChooseAsync(
            string userMessage, CancellationToken ct)
        {
            ModelCalls++;
            return Task.FromResult(ModelDown ? null : _next)!;
        }

        public void Add(Feedbacks entry) => _pending.Add(entry);

        /// <summary>Refuses a repeated primary key, as MySQL does.</summary>
        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            if (_pending.Count > 0)
            {
                BeforeSave?.Invoke();
            }
            if (_pending.Any(p => Ratings.Any(r => r.Id == p.Id)))
            {
                throw new WriteConflictException(new Exception("duplicate"));
            }
            Ratings.AddRange(_pending);
            _pending.Clear();
            return Task.FromResult(1);
        }

        public void DiscardPendingChanges() => _pending.Clear();
        public void Forget(object entity) { }
        public Task ReloadAsync(object entity, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(
            CancellationToken ct = default)
            => Task.FromResult<IUnitOfWorkTransaction>(this);
        public Task CommitAsync(CancellationToken ct = default)
            => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken ct = default)
            => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task<IAsyncDisposable?> TryAcquireAsync(
            string key, CancellationToken ct)
            => Task.FromResult<IAsyncDisposable?>(this);
    }

    /// <summary>
    /// An interface answered by one function, so a port with twenty members
    /// can be faked by the three a test reaches. No mocking library: this
    /// project has none.
    /// </summary>
    public class Stub : DispatchProxy
    {
        private Func<string, object?[], object?> _reply = null!;

        public static T Of<T>(Func<string, object?[], object?> reply)
            where T : class
        {
            var proxy = Create<T, Stub>();
            ((Stub)(object)proxy)._reply = reply;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => _reply(method!.Name, args ?? []);
    }
}

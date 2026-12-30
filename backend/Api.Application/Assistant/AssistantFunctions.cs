using System.Text.Json;
using System.Text.RegularExpressions;
using Api.Abstractions;
using Api.Diary;
using Api.Feedback;
using Api.Http;
using Api.Planning;
using Api.Profile;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Assistant;

/// <summary>
/// Carries out the function the model named, by calling the use case a
/// screen would have called.
/// </summary>
///
/// <remarks>
/// <para>No rule of the application is restated here. What this adds is what
/// the controllers get from model binding and a screen gets from its
/// buttons: arguments are checked because nothing upstream checked them, and
/// a dish is one the user can really mean.</para>
///
/// <para>The user id is always the token's. No function has a parameter for
/// one.</para>
/// </remarks>
public sealed class AssistantFunctions(
    ListDiary diary,
    GetPlanByDate planByDate,
    RateFood rateFood,
    SetPlanItemStatus setStatus,
    IMealPlanRepository plans,
    IFeedbackReader ratings,
    IConfirmationTokens tokens,
    IRequestLock locks,
    IUnitOfWork uow,
    ILogger<AssistantFunctions> log)
{
    public const string GetRecentMeals = "get_recent_meals";
    public const string RateFoodName = "rate_food";
    public const string GetRecommendations = "get_recommendations";

    /// <summary>How far back "gần đây" reaches when no date is given.</summary>
    public const int RecentDays = 3;

    public Task<UseCaseResult<TextCommandResponse>> RunAsync(
        string uid, string requestId, string sentence, AssistantCall call,
        IReadOnlyList<MealReference> meals, CancellationToken ct)
        => call.Name switch
        {
            GetRecentMeals => RecentMealsAsync(uid, requestId, call.Args, ct),
            RateFoodName => RateAsync(
                uid, requestId, sentence, call.Args, meals, ct),
            GetRecommendations => RecommendAsync(uid, requestId, call.Args, ct),
            _ => Task.FromResult(Unknown(requestId, call.Name)),
        };

    /// <summary>
    /// Answers the question the assistant itself asked, without the model.
    ///
    /// <para>Returns <c>null</c> when the sentence does not fit the question
    /// — then the context is dropped and the sentence goes to the model as
    /// usual, so the user can change the subject at any time.</para>
    ///
    /// <para>Only a sentence that fits CLEARLY is taken: a dish from the
    /// list, or a number from 1 to 5. Anything looser would mean guessing
    /// at the model's job with worse tools.</para>
    /// </summary>
    public Task<UseCaseResult<TextCommandResponse>>? ResumeAsync(
        string uid, string requestId, string sentence,
        PendingClarification pending, IReadOnlyList<MealReference> meals,
        CancellationToken ct)
    {
        if (pending.Intent != RateFoodName || pending.UserId != uid)
        {
            return null;
        }

        // The dish is settled and the stars are what is missing.
        //
        // By `meal_refs`, not by name: `Resolve` only accepts a name the
        // user actually SAID — that is what stops the model inventing one —
        // and "4 sao" contains no dish name at all. The refs are looked up
        // from the id the question was signed with, so the sentence does
        // not have to name the dish a second time.
        if (pending.FoodId is { } settled)
        {
            if (Stars(sentence) is not { } stars)
            {
                return null;
            }
            var refs = meals
                .Where(m => m.FoodId == settled)
                .Select(m => m.Ref)
                .ToArray();
            return refs.Length == 0
                ? null
                : RateAsync(
                    uid, requestId, sentence,
                    Args(new { meal_refs = refs, rating = stars }),
                    meals, ct);
        }

        // The question was which dish. Only a name actually on the list
        // counts — `Resolve` is the same matcher the model's answer goes
        // through, so "phở" picks the same row either way.
        var named = MealReferences
            .Resolve(meals, [], sentence, sentence)
            .DistinctBy(m => m.FoodId)
            .ToList();
        return named.Count != 1
            ? null
            : RateAsync(
                uid, requestId, sentence,
                Args(new { food_name = named[0].FoodName }),
                meals, ct);
    }

    /// <summary>A whole 1–5 in the sentence, or <c>null</c>.</summary>
    private static int? Stars(string sentence)
    {
        foreach (Match m in Regex.Matches(sentence, @"\d+"))
        {
            if (int.TryParse(m.Value, out var n) && n is >= 1 and <= 5)
            {
                return n;
            }
        }
        return null;
    }

    private static JsonElement Args(object shape)
        => JsonSerializer.SerializeToElement(shape);

    private UseCaseResult<TextCommandResponse> Unknown(
        string requestId, string name)
    {
        log.LogWarning(
            "Assistant {RequestId}: the model named {Function}, which was "
            + "never declared.", requestId, name);
        return RunTextCommand.Unsupported(requestId);
    }

    // ── get_recent_meals ─────────────────────────────────────────────────

    private async Task<UseCaseResult<TextCommandResponse>> RecentMealsAsync(
        string uid, string requestId, JsonElement args, CancellationToken ct)
    {
        if (!FunctionArguments.TryDate(args, "from_date", out var from)
            || !FunctionArguments.TryDate(args, "to_date", out var to)
            || !TryMeal(args, out var meal))
        {
            return Clarify(uid, requestId, GetRecentMeals,
                "Mình chưa rõ bạn muốn xem ngày nào. Bạn nói lại giúp nhé.");
        }

        // One end given means that one day; none means the last few.
        var today = Clock.Today;
        var start = from ?? to ?? today.AddDays(1 - RecentDays);
        var end = to ?? from ?? today;

        var result = await diary.HandleAsync(uid, start, end, meal, ct);
        if (result.Error is { } error) return error;

        var entries = result.Value!.Days.SelectMany(d => d.Entries).ToList();
        var when = (meal is null ? "" : MealLabels.Name(meal) + " ")
            + (start == end ? Day(start) : $"từ {start:dd/MM} đến {end:dd/MM}");
        return new TextCommandResponse
        {
            RequestId = requestId,
            Status = AssistantStatus.Completed,
            Intent = GetRecentMeals,
            Message = entries.Count == 0
                ? $"Nhật ký {when} chưa có món nào."
                : $"Nhật ký {when} có {entries.Count} món: "
                    + Names(entries.Select(e => e.Food.Name)) + ".",
            RecentMeals = result.Value,
        };
    }

    // ── get_recommendations ──────────────────────────────────────────────

    private async Task<UseCaseResult<TextCommandResponse>> RecommendAsync(
        string uid, string requestId, JsonElement args, CancellationToken ct)
    {
        if (!FunctionArguments.TryDate(args, "date", out var date)
            || !TryMeal(args, out var meal))
        {
            return Clarify(uid, requestId, GetRecommendations,
                "Mình chưa rõ bạn hỏi ngày hay bữa nào. Bạn nói lại giúp nhé.");
        }

        var today = Clock.Today;
        var day = date ?? today;

        // Building a plan is a write, and the date is the model's reading of
        // a sentence. Today and tomorrow are what people ask about; any
        // other day is shown if it exists and not created if it does not.
        var mayGenerate = day == today || day == today.AddDays(1);
        var result = await planByDate.HandleAsync(uid, day, mayGenerate, ct);
        if (result.Error is { } error) return error;

        var plan = result.Value!;
        var shown = plan.Meals
            .Where(m => meal is null || m.MealType == meal)
            .Select(m => new MealDto
            {
                MealType = m.MealType,
                TargetCaloriesKcal = m.TargetCaloriesKcal,
                ActualCaloriesKcal = m.ActualCaloriesKcal,
                Items = m.Items
                    .Where(i => i.Status != MealItemStatus.Replaced)
                    .ToList(),
            })
            .Where(m => m.Items.Count > 0)
            .ToList();

        var when = (meal is null ? "" : MealLabels.Name(meal) + " ") + Day(day);
        return new TextCommandResponse
        {
            RequestId = requestId,
            Status = AssistantStatus.Completed,
            Intent = GetRecommendations,
            Message = shown.Count == 0
                ? $"Thực đơn {when} chưa có món nào."
                : $"Gợi ý cho {when}: " + string.Join("; ", shown.Select(m =>
                    (meal is null ? MealLabels.Name(m.MealType) + " " : "")
                    + Names(m.Items.Select(i => i.Food.Name)))) + ".",
            Recommendations = new AssistantPlanDto
            {
                PlanId = plan.Id,
                Date = plan.PlanDate,
                Meals = shown,
            },
        };
    }

    // ── rate_food ────────────────────────────────────────────────────────

    private async Task<UseCaseResult<TextCommandResponse>> RateAsync(
        string uid, string requestId, string sentence, JsonElement args,
        IReadOnlyList<MealReference> meals, CancellationToken ct)
    {
        var name = FunctionArguments.Text(args, "food_name");
        var matches = MealReferences.Resolve(
            meals, FunctionArguments.TextList(args, "meal_refs").ToList(), name,
            sentence);

        var foods = matches.DistinctBy(m => m.FoodId).ToList();
        if (foods.Count == 0)
        {
            return Clarify(uid, requestId, RateFoodName,
                $"Mình không thấy {(name is null ? "món đó" : $"món “{name}”")} "
                + $"trong nhật ký {MealReferences.DiaryDays} ngày qua hoặc "
                + "thực đơn hôm nay và hôm qua.");
        }
        if (foods.Count > 1)
        {
            return Clarify(uid, requestId, RateFoodName,
                "Bạn muốn đánh giá món nào: "
                + string.Join(", ", foods.Select(f => f.FoodName)) + "?",
                foods.Select(f => new AssistantFoodOptionDto
                {
                    FoodId = f.FoodId,
                    Name = f.FoodName,
                }).ToList());
        }

        // The latest sitting, when the same dish matched on several days.
        var dish = matches.MaxBy(m => m.Date)!;

        // `[Range(1, 5)]` on the request only runs in model binding, and
        // this request never goes through it.
        if (FunctionArguments.Number(args, "rating") is not { } stars
            || stars is < 1 or > 5 || stars != Math.Floor(stars))
        {
            // The dish travels with the question, so "4 sao" on its own
            // is answerable without the model seeing it at all.
            return Clarify(
                uid, requestId, RateFoodName,
                $"Bạn muốn cho {dish.FoodName} mấy sao, từ 1 đến 5?",
                foodId: dish.FoodId, foodName: dish.FoodName);
        }

        if (dish.PlanItemId is { } itemId)
        {
            return AskIfEaten(uid, requestId, dish, itemId, (int)stars);
        }
        return await StoreAsync(
            uid, requestId, dish.FoodId, (int)stars, dish.Date, ct);
    }

    /// <summary>
    /// The dish is on the plan and not in the diary, so whether it was eaten
    /// is a fact only the user has. Writes nothing.
    /// </summary>
    private UseCaseResult<TextCommandResponse> AskIfEaten(
        string uid, string requestId, MealReference dish, string itemId,
        int stars)
    {
        var (token, expiresAt) = tokens.Issue(new EatenRatingConfirmation(
            uid, requestId, itemId, dish.FoodId, stars, dish.Date));
        return new TextCommandResponse
        {
            RequestId = requestId,
            Status = AssistantStatus.ConfirmationRequired,
            Intent = RateFoodName,
            Message = $"{dish.FoodName} chưa có trong nhật ký. Bạn đã ăn món "
                + $"này trong {MealLabels.Name(dish.MealType)} {Day(dish.Date)} "
                + $"chưa? Nếu rồi, mình sẽ ghi vào nhật ký và chấm {stars} sao.",
            Confirmation = new AssistantConfirmationDto
            {
                Token = token,
                ExpiresAt = expiresAt,
                FoodId = dish.FoodId,
                FoodName = dish.FoodName,
                Date = dish.Date,
                MealType = dish.MealType,
                Rating = stars,
            },
        };
    }

    /// <summary>
    /// The user pressed confirm. The model is not involved: everything this
    /// does was fixed when the token was signed.
    /// </summary>
    public async Task<UseCaseResult<TextCommandResponse>> ConfirmAsync(
        string uid, string token, CancellationToken ct)
    {
        if (tokens.Read(token) is not var (what, expired) || what.UserId != uid)
        {
            log.LogWarning(
                "Assistant: {User} sent a confirmation that is not theirs or "
                + "was not issued here.", uid);
            return Refused("Mã xác nhận không hợp lệ");
        }

        // One at a time. The rating's primary key would stop a second
        // rating, but `food_diary` has no unique key: two of these arriving
        // together would each see no diary line and each write one.
        await using var held = await locks.TryAcquireAsync(
            AssistantIds.Rating(uid, what.RequestId), ct);
        if (held is null)
        {
            return new UseCaseError(
                409, ErrorCode.RequestInProgress,
                "Yêu cầu này đang được xử lý, hãy thử lại sau giây lát");
        }

        // Before the expiry: someone retrying because the first answer got
        // lost should learn that it worked, however late they ask.
        if (await ReplayAsync(uid, what.RequestId, ct) is { } done)
        {
            return done;
        }
        if (expired)
        {
            return Refused("Yêu cầu xác nhận đã hết hạn, hãy nói lại câu lệnh");
        }

        // The plan may have changed since the question was asked. Ownership
        // is `SetPlanItemStatus`'s to check, and it does.
        var item = await plans.FindItemAsync(what.PlanItemId, ct);
        if (item is null || item.FoodId != what.FoodId
            || item.Status == MealItemStatus.Replaced)
        {
            return Refused("Thực đơn đã thay đổi, hãy nói lại câu lệnh");
        }

        var eaten = await setStatus.HandleAsync(
            uid, what.PlanItemId,
            new UpdateItemStatusRequest { Status = MealItemStatus.Eaten }, ct);
        if (eaten.Error is { } error) return error;

        return await StoreAsync(
            uid, what.RequestId, what.FoodId, what.Rating, what.Date, ct);
    }

    /// <param name="on">
    /// The day of the sitting, for the answer to carry back — see
    /// <see cref="AssistantRatingDto.Date"/>. Not read by the write: which
    /// day a dish was eaten is the diary's business, and a rating is about
    /// the dish.
    /// </param>
    private async Task<UseCaseResult<TextCommandResponse>> StoreAsync(
        string uid, string requestId, string foodId, int stars,
        DateOnly? on, CancellationToken ct)
    {
        UseCaseResult<FeedbackResponse> result;
        try
        {
            result = await rateFood.HandleAsync(
                uid,
                new CreateFeedbackRequest { FoodId = foodId, Rating = stars },
                ct,
                entryId: AssistantIds.Rating(uid, requestId));
        }
        catch (WriteConflictException)
        {
            // The same request, twice at once, and this one lost. The row
            // that refused ours is the answer to both.
            uow.DiscardPendingChanges();
            if (await ReplayAsync(uid, requestId, ct) is { } done)
            {
                return done;
            }
            throw;
        }
        if (result.Error is { } error) return error;

        var stored = result.Value!;
        return Rated(requestId, replayed: false, new AssistantRatingDto
        {
            Id = stored.Id,
            FoodId = stored.FoodId,
            FoodName = stored.FoodName,
            Rating = stored.Rating,
            Date = on,
            CreatedAt = stored.CreatedAt,
        });
    }

    /// <summary>
    /// The result of this request if it has already been carried out, or
    /// <c>null</c> if it has not.
    /// </summary>
    public async Task<TextCommandResponse?> ReplayAsync(
        string uid, string requestId, CancellationToken ct)
    {
        var id = AssistantIds.Rating(uid, requestId);
        if (await ratings.FindMineAsync(uid, id, ct) is not { } stored)
        {
            return null;
        }
        var food = await ratings.FoodBriefAsync(stored.FoodId, ct);

        // No `Date`: the stored row says which dish and how many stars,
        // never which sitting, and this answer is given before the week of
        // meals is read — reading it here would put a diary query on every
        // retry to fill in a shortcut button. The client keeps the day from
        // the confirmation it was shown, which covers the retry that
        // actually happens: the one right after confirming.
        return Rated(requestId, replayed: true, new AssistantRatingDto
        {
            Id = stored.Id,
            FoodId = stored.FoodId,
            FoodName = food?.Name ?? string.Empty,
            Rating = stored.Rating,
            CreatedAt = stored.CreatedAt,
        });
    }

    private static TextCommandResponse Rated(
        string requestId, bool replayed, AssistantRatingDto rating)
        => new()
        {
            RequestId = requestId,
            Status = AssistantStatus.Completed,
            Intent = RateFoodName,
            Message = $"Đã đánh giá {rating.FoodName} {rating.Rating}/5 sao.",
            Replayed = replayed,
            Rating = rating,
        };

    // ── Shared ───────────────────────────────────────────────────────────

    /// <summary>
    /// A question back to the user, carrying what it is a question ABOUT.
    ///
    /// <para>The token is the whole point. Without it the next sentence
    /// arrives alone, and one dish name on its own looks nothing like a
    /// rating — measured on a live run, the model read it as
    /// <c>get_recent_meals</c> and reported that the dish had been eaten.
    /// True, and not what was asked.</para>
    /// </summary>
    private TextCommandResponse Clarify(
        string uid, string requestId, string intent, string message,
        List<AssistantFoodOptionDto>? options = null,
        string? foodId = null, string? foodName = null)
    {
        var (token, expiresAt) = tokens.IssueContext(
            new PendingClarification(uid, intent, foodId, foodName));
        return new TextCommandResponse
        {
            RequestId = requestId,
            Status = AssistantStatus.ClarificationRequired,
            Intent = intent,
            Message = message,
            Options = options,
            ContextToken = token,
            ContextExpiresAt = expiresAt,
        };
    }

    private static UseCaseError Refused(string message)
        => new(409, ErrorCode.ConfirmationInvalid, message);

    private static bool TryMeal(JsonElement args, out string? meal)
    {
        meal = FunctionArguments.Text(args, "meal_type");
        return meal is null || Enums.MealType.Contains(meal);
    }

    private static string Day(DateOnly day)
    {
        var today = Clock.Today;
        return day == today ? "hôm nay"
            : day == today.AddDays(-1) ? "hôm qua"
            : day == today.AddDays(1) ? "ngày mai"
            : $"ngày {day:dd/MM}";
    }

    /// <summary>Enough names to read aloud; the data has all of them.</summary>
    private static string Names(IEnumerable<string> names)
    {
        const int Shown = 6;
        var all = names.ToList();
        return string.Join(", ", all.Take(Shown))
            + (all.Count > Shown ? $" và {all.Count - Shown} món khác" : "");
    }
}

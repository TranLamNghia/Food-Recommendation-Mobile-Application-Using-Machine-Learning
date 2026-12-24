using Api.Abstractions;
using Api.Auth;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Onboarding;

/// <summary>Sizes and thresholds shared by §7.4.2 and §7.4.3.</summary>
public static class SurveySizes
{
    public const int DeckSizeDefault = 30;
    public const int DeckSizeMin = 20;
    public const int DeckSizeMax = 50;

    /// <summary>
    /// How many opinionated swipes a session must carry — or every safe
    /// food the user has, if that is fewer.
    /// </summary>
    public const int MinOpinionated = 20;

    /// <summary>The action that means "no opinion".</summary>
    public const string ActionUnknown = "unknown";

    /// <summary>
    /// The two states that stop a survey before it starts, in the order §4
    /// expects the frontend to resolve them.
    /// </summary>
    public static async Task<UseCaseError?> BlockedAsync(
        ISurveyReader reader, string uid, CancellationToken ct)
    {
        if (await reader.OnboardingCompletedAtAsync(uid, ct) is not null)
        {
            return new UseCaseError(
                409, ErrorCode.OnboardingAlreadyCompleted,
                "Bạn đã hoàn tất khảo sát khẩu vị trước đó");
        }

        // The deck itself needs the user's CONDITIONS, not their profile.
        // The health profile is required because §7.4.1 says so, and because
        // the screen after this one cannot work without Step 1's energy
        // target anyway — finding that out after thirty swipes would waste
        // them.
        if (!await reader.HasProfileAsync(uid, ct))
        {
            return new UseCaseError(
                409, ErrorCode.ProfileRequired, "Chưa khai báo hồ sơ sức khỏe");
        }

        return null;
    }
}

/// <summary>Draw the swipe deck — specification §7.4.2.</summary>
public sealed class GetSurveyDeck(
    ISurveyReader reader,
    IMlClient ml,
    ILogger<GetSurveyDeck> log)
{
    public async Task<UseCaseResult<SurveyDeckResponse>> HandleAsync(
        string uid, int size, CancellationToken ct)
    {
        if (size is < SurveySizes.DeckSizeMin or > SurveySizes.DeckSizeMax)
        {
            return UseCaseError.Invalid(
                "size",
                $"Số món phải trong khoảng {SurveySizes.DeckSizeMin} đến "
                + $"{SurveySizes.DeckSizeMax}");
        }

        if (await SurveySizes.BlockedAsync(reader, uid, ct) is { } blocked)
        {
            return blocked;
        }

        var deck = await ml.SurveyDeckAsync(
            new MlSurveyDeckRequest { UserId = uid, Size = size }, ct);
        if (!deck.Ok)
        {
            return Report(deck.Failure!, log);
        }

        var ids = deck.Required.FoodIds;
        var cards = await reader.CardsAsync(ids, ct);

        if (cards.Count < ids.Count)
        {
            // A food the ML service chose but this side cannot describe
            // means it has no `food_nutrition` row. Logged with the ids
            // rather than swallowed: the deck is still usable, but the
            // catalogue has a hole, and the same hole makes that food
            // unusable in a meal plan too.
            log.LogWarning(
                "Survey deck: {Missing} of {Total} foods have no "
                + "food_nutrition row and were dropped from the deck: {Ids}",
                ids.Count - cards.Count, ids.Count,
                string.Join(", ", ids.Where(i => !cards.ContainsKey(i))));
        }

        // The ML service's order IS the answer — the first food is the most
        // typical of the catalogue, the later ones progressively more
        // distinctive — so the deck is rebuilt in that order rather than in
        // whatever order the rows came back.
        var items = ids
            .Where(cards.ContainsKey)
            .Select(id => cards[id])
            .Select(c => new SurveyFoodDto
            {
                Id = c.Id,
                Name = c.Name,
                ImageUrl = c.ImageUrl,
                CategoryName = c.CategoryName,
                SpiceLevel = c.SpiceLevel,
                DishRole = c.DishRole,
                CaloriesKcal = c.CaloriesKcal,
                ServingSizeG = c.ServingSizeG,
                Tags = c.Tags,
            })
            .ToList();

        foreach (var warning in deck.Required.Warnings)
        {
            // Information, not warning: these describe the catalogue (584 of
            // 771 foods are not spicy), and they are true on every call. At
            // warning level they would train everyone to ignore the log.
            log.LogInformation(
                "Survey deck for {User}: {Warning}", uid, warning);
        }

        return new SurveyDeckResponse
        {
            // Minted here, not by the ML service: the session is this
            // backend's unit of work — it is what ties the `interactions`
            // rows together and what makes a re-submission recognisable.
            SessionId = Guid.NewGuid().ToString(),
            TotalItems = items.Count,
            MinRequired = Math.Min(SurveySizes.MinOpinionated, items.Count),
            Items = items,
        };
    }

    internal static UseCaseError Report(MlFailure failure, ILogger log)
    {
        log.Log(
            failure.IsSystemFault() ? LogLevel.Error : LogLevel.Information,
            "Onboarding survey: {Detail}", failure.Detail);
        return failure.ToUseCaseError();
    }
}

/// <summary>Submit the session — specification §7.4.3.</summary>
public sealed class SubmitSurvey(
    ISurveyReader reader,
    ISurveyRepository swipesRepo,
    IUserRepository users,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<SubmitSurvey> log)
{
    public async Task<UseCaseResult<SurveySubmitResponse>> HandleAsync(
        string uid, SurveySubmitRequest req, CancellationToken ct)
    {
        // `sessionId` goes into a CHAR(36) column and is compared as a
        // string. Checked for the UUID shape here so a client sending
        // something else gets a named field back instead of a MySQL
        // truncation error — or, worse, a row that silently stores the first
        // 36 characters of whatever was sent.
        if (!Guid.TryParse(req.SessionId, out var session))
        {
            return UseCaseError.Invalid(
                "sessionId", "Mã phiên khảo sát không hợp lệ");
        }

        var swipes = req.Swipes!;

        // The schema deliberately allows a user to swipe the same food twice
        // in two different sessions, so that two sessions can be compared.
        // Within ONE session it is a client bug, and it has to be named: the
        // two answers would both be stored, and Rocchio would count that
        // food twice.
        var duplicates = swipes
            .GroupBy(s => s.FoodId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key!)
            .ToList();
        if (duplicates.Count > 0)
        {
            return UseCaseError.Invalid(
                "swipes", "foodId lặp lại: " + string.Join(", ", duplicates));
        }

        var user = await users.FindAsync(uid, ct);
        if (user is null)
        {
            return new UseCaseError(
                401, ErrorCode.TokenInvalid, "Tài khoản không còn tồn tại");
        }
        if (user.OnboardingCompletedAt is not null)
        {
            return new UseCaseError(
                409, ErrorCode.OnboardingAlreadyCompleted,
                "Bạn đã hoàn tất khảo sát khẩu vị trước đó");
        }

        var ids = swipes.Select(s => s.FoodId!).ToList();
        var missing = ids
            .Except(await reader.VisibleFoodIdsAsync(ids, uid, ct))
            .ToList();
        if (missing.Count > 0)
        {
            // 404 rather than 400: §7.4.3 gives this case `NOT_FOUND`. The
            // ids are echoed back because a deck cached on the device can
            // outlive a food being deactivated, and then the app has to know
            // which card to drop.
            return UseCaseError.NotFound(
                "Không tìm thấy món ăn: " + string.Join(", ", missing));
        }

        var opinionated = swipes.Count(
            s => s.Action != SurveySizes.ActionUnknown);
        var required = await RequiredOpinionatedAsync(uid, opinionated, ct);
        if (required.Error is { } problem)
        {
            return problem;
        }
        if (opinionated < required.Count)
        {
            return new UseCaseError(
                422, ErrorCode.OnboardingInsufficient,
                $"Cần vuốt thêm {required.Count - opinionated} món nữa để "
                + "hoàn tất khảo sát",
                "swipes",
                $"Có {opinionated} lượt có ý kiến, cần tối thiểu "
                + $"{required.Count}");
        }

        // ── ① the swipes, in one transaction ──
        var sessionId = session.ToString();
        var now = Clock.Now;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            await swipesRepo.ClearSessionAsync(uid, sessionId, ct);

            foreach (var swipe in swipes)
            {
                swipesRepo.Add(new Interactions
                {
                    Id = Guid.NewGuid().ToString(),
                    UserId = uid,
                    FoodId = swipe.FoodId!,
                    Action = swipe.Action!,
                    SessionId = sessionId,
                    // One timestamp for the whole session: §7.4.3 says the
                    // client does not send per-swipe times, because this is
                    // one event in the data.
                    InteractedAt = now,
                });
            }

            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        // ── ② the preference vector, in the ML service ──
        //
        // AFTER THE COMMIT, necessarily: that service reads the rows over its
        // own connection and cannot see an open transaction's writes.
        var rebuilt = await ml.RebuildProfileAsync(uid, ct);
        if (!rebuilt.Ok)
        {
            // The swipes stay. `onboarding_completed_at` is still NULL, so
            // the client can send exactly this body again and the session
            // replaces itself. Nothing has to be undone, which is why the
            // order is this way round.
            log.LogWarning(
                "Onboarding for {User}: {Count} swipes are stored but the "
                + "preference vector could not be built, so the account is "
                + "NOT marked as onboarded. The same request can be retried. "
                + "{Detail}",
                uid, swipes.Count, rebuilt.Failure!.Detail);
            return GetSurveyDeck.Report(rebuilt.Failure!, log);
        }

        // ── ③ the stamp, last ──
        user.OnboardingCompletedAt = now;
        user.UpdatedAt = now;
        await uow.SaveChangesAsync(ct);

        var profile = rebuilt.Required;
        return new SurveySubmitResponse
        {
            SessionId = sessionId,
            OnboardingCompletedAt = now,
            Recorded = new SurveyRecordedDto
            {
                Total = swipes.Count,
                Opinionated = opinionated,
                Skipped = swipes.Count - opinionated,
                // What the F1 filter removed, derived rather than guessed:
                // the ML service reports how many signals it could actually
                // use, and the gap is the foods this user may not eat.
                // Clamped at 0 because the two numbers come from two
                // processes — a food deactivated between the write and the
                // rebuild would otherwise produce a negative count.
                DroppedUnsafe = Math.Max(
                    0, opinionated - (int)profile.NSignals),
            },
            PreferenceProfile = new SurveyProfileDto
            {
                Stage = profile.Stage,
                NSignals = (int)profile.NSignals,
                Alpha = profile.Alpha,
                FeatureVersion = profile.FeatureVersion,
            },
            TasteSummary = await reader.TasteSummaryAsync(uid, swipes, ct),
        };
    }

    /// <summary>
    /// How many opinionated swipes this user has to send.
    ///
    /// <para>The ML service is asked only when the submission is already
    /// short, since the answer can never exceed
    /// <see cref="SurveySizes.MinOpinionated"/> — so a session with twenty
    /// or more opinionated swipes needs no call at all, and the happy path
    /// costs nothing.</para>
    /// </summary>
    private async Task<(int Count, UseCaseError? Error)>
        RequiredOpinionatedAsync(
            string uid, int opinionated, CancellationToken ct)
    {
        if (opinionated >= SurveySizes.MinOpinionated)
        {
            return (SurveySizes.MinOpinionated, null);
        }

        var deck = await ml.SurveyDeckAsync(
            new MlSurveyDeckRequest
            {
                UserId = uid,
                Size = SurveySizes.DeckSizeMax,
            }, ct);
        if (!deck.Ok)
        {
            return (SurveySizes.MinOpinionated,
                    GetSurveyDeck.Report(deck.Failure!, log));
        }

        return (Math.Min(
            SurveySizes.MinOpinionated, deck.Required.NFoodsAfterF1), null);
    }
}

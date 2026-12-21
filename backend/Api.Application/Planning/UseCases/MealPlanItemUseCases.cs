using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Planning;

/// <summary>Finding an item and refusing what is not this user's.</summary>
public static class ItemAccess
{
    /// <summary>
    /// <para>The <c>403</c>-not-<c>404</c> choice is §7.6.3's and applies
    /// here too: the row exists, it is simply someone else's. The ids are
    /// UUIDs, so confirming existence tells an attacker nothing.</para>
    /// </summary>
    public static async Task<(MealPlanItems? Item, MealPlans? Plan,
        UseCaseError? Error)> LocateAsync(
            IMealPlanRepository plans, ILogger log,
            string id, string uid, CancellationToken ct)
    {
        var item = await plans.FindItemAsync(id, ct);
        if (item is null)
        {
            return (null, null,
                    UseCaseError.NotFound("Không tìm thấy món trong thực đơn"));
        }

        var plan = await plans.FindAsync(item.MealPlanId, ct);
        if (plan is null)
        {
            // Unreachable while the foreign key is in place; reported rather
            // than dereferenced, because the alternative is a null reference
            // that says nothing about which row is orphaned.
            log.LogError(
                "Meal plan item {Item} references plan {Plan}, which does "
                + "not exist.", item.Id, item.MealPlanId);
            return (null, null, new UseCaseError(
                500, ErrorCode.InternalError, "Lỗi máy chủ, vui lòng thử lại"));
        }

        if (plan.UserId != uid)
        {
            return (null, null, UseCaseError.Forbidden(
                "Món này không thuộc thực đơn của bạn"));
        }

        return (item, plan, null);
    }

    public static UseCaseError Report(MlFailure failure, ILogger log)
    {
        log.Log(
            failure.IsSystemFault() ? LogLevel.Error : LogLevel.Information,
            "Meal plan item: {Detail}", failure.Detail);
        return failure.ToUseCaseError();
    }
}

/// <summary>What else could go here — specification §7.6.4.</summary>
public sealed class ListAlternatives(
    IMealPlanRepository plans,
    IMlClient ml,
    ILogger<ListAlternatives> log)
{
    public const int DefaultLimit = 5;
    public const int MaxLimit = 20;

    public async Task<UseCaseResult<AlternativesResponse>> HandleAsync(
        string uid, string id, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
        {
            return UseCaseError.Invalid(
                "limit", $"limit phải trong khoảng 1 đến {MaxLimit}");
        }

        var (item, plan, problem) =
            await ItemAccess.LocateAsync(plans, log, id, uid, ct);
        if (problem is { } refusal) return refusal;

        var nutrition = await plans.NutritionByFoodAsync([item!.FoodId], ct);
        if (!nutrition.TryGetValue(item.FoodId, out var originalNutrition))
        {
            // The dish's own food has no nutrition row, so there is nothing
            // to compare a candidate's energy against. A 404 on the item
            // would be wrong — the item exists — and inventing 0 kcal would
            // make every candidate look like a large change.
            log.LogError(
                "Meal plan item {Item} points at food {Food}, which has no "
                + "food_nutrition row.", item.Id, item.FoodId);
            return new UseCaseError(
                500, ErrorCode.InternalError, "Lỗi máy chủ, vui lòng thử lại");
        }

        var originalKcal =
            originalNutrition.CaloriesKcal * item.PortionMultiplier;

        // Dishes already in this plan are excluded: suggesting a dish the
        // user is eating in another meal today would put it on the plate
        // twice, which Step 4 spends its whole `usedIds` bookkeeping
        // avoiding.
        var inPlan = await plans.FoodIdsInPlanAsync(plan!.Id, ct);

        // The whole catalogue, scored. The F1 filter runs inside the ML
        // service, so what comes back is already safe for this user, and
        // that filter is not reimplemented here.
        var scored = await ml.PredictAsync(
            new MlPredictRequest
            {
                UserId = uid,
                ExcludeFoodIds = inPlan,
                ContextMealType = item.MealType,
            },
            ct);
        if (!scored.Ok)
        {
            return ItemAccess.Report(scored.Failure!, log);
        }

        var scores = scored.Required.Scores
            .GroupBy(s => s.FoodId)
            .ToDictionary(g => g.Key, g => g.First().Score);

        // Same role, and visible to this user. The role is what makes a dish
        // interchangeable: a soup can only be replaced by a soup — otherwise
        // a lunch ends up with two mains and no vegetable.
        var role = await plans.DishRoleOfAsync(item.FoodId, ct)
                   ?? string.Empty;
        var sameRole = await plans.VisibleIdsInRoleAsync(
            uid, role, item.FoodId, ct);

        var ranked = sameRole
            .Where(scores.ContainsKey)
            .OrderByDescending(fid => scores[fid])
            // A second key so that two foods with the same score always come
            // back in the same order; without it the list reshuffles between
            // two identical requests.
            .ThenBy(fid => fid, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        var cards = await plans.CardsAsync(ranked, ct);
        var candidateNutrition = await plans.NutritionByFoodAsync(ranked, ct);

        var dayKcal = await plans.EnergyOnPlateAsync(plan.Id, ct);
        var target = (decimal)plan.TargetCaloriesKcal;

        var alternatives = new List<AlternativeDto>();
        foreach (var fid in ranked)
        {
            if (!cards.TryGetValue(fid, out _)
                || !candidateNutrition.TryGetValue(fid, out var n))
            {
                continue;
            }

            // One standard serving of the candidate. Not the original's
            // portion: a user swapping rice for soup is not asking for 400 g
            // of soup.
            var candidateKcal = n.CaloriesKcal;
            var afterSwap = dayKcal - originalKcal + candidateKcal;
            var deviation = target <= 0
                ? 0m
                : 100m * (afterSwap - target) / target;

            alternatives.Add(new AlternativeDto
            {
                Food = MealPlanFigures.Brief(fid, cards),
                ServingSizeG = n.ServingSizeG,
                PredictedScore = Math.Round(
                    (decimal)scores[fid], 4, MidpointRounding.AwayFromZero),
                CalorieDeltaKcal = Math.Round(
                    candidateKcal - originalKcal, 2,
                    MidpointRounding.AwayFromZero),
                KeepsWithinTolerance =
                    Math.Abs(deviation) <= MealPlanFigures.ToleranceP,
            });
        }

        var originalCard = await plans.CardsAsync([item.FoodId], ct);
        originalCard.TryGetValue(item.FoodId, out var original);

        return new AlternativesResponse
        {
            OriginalItem = new AlternativeOriginalDto
            {
                Id = item.Id,
                FoodName = original?.Name ?? string.Empty,
                CaloriesKcal = Math.Round(
                    originalKcal, 2, MidpointRounding.AwayFromZero),
                DishRole = role,
            },
            Alternatives = alternatives,
        };
    }
}

/// <summary>Replace a dish — specification §7.6.5.</summary>
public sealed class ReplacePlanItem(
    IMealPlanRepository plans,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<ReplacePlanItem> log)
{
    public async Task<UseCaseResult<MealPlanResponse>> HandleAsync(
        string uid, string id, ReplaceItemRequest req, CancellationToken ct)
    {
        var (item, plan, problem) =
            await ItemAccess.LocateAsync(plans, log, id, uid, ct);
        if (problem is { } refusal) return refusal;

        if (item!.Status == MealItemStatus.Replaced)
        {
            // The row is a record of a swap that already happened. Replacing
            // it again would chain `replaced_by_food_id` through a dish that
            // was never on the plate, and §4.6 reads that column as "what
            // this user chose instead".
            return UseCaseError.Invalid(
                "id",
                "Món này đã được thay thế trước đó, hãy thao tác trên món "
                + "đang có trong thực đơn");
        }

        var newFoodId = req.NewFoodId!;
        if (newFoodId == item.FoodId)
        {
            return UseCaseError.Invalid(
                "newFoodId", "Món mới trùng với món đang có trong thực đơn");
        }

        if (await plans.FindVisibleFoodAsync(newFoodId, uid, ct) is null)
        {
            return UseCaseError.Invalid("newFoodId", "Không tìm thấy món ăn này");
        }

        var nutrition = await plans.NutritionByFoodAsync([newFoodId], ct);
        if (!nutrition.TryGetValue(newFoodId, out var newNutrition))
        {
            log.LogError(
                "Food {Food} has no food_nutrition row, so it cannot be put "
                + "into a meal plan.", newFoodId);
            return UseCaseError.Invalid(
                "newFoodId",
                "Món ăn này chưa có dữ liệu dinh dưỡng, chưa dùng được");
        }

        var portion = req.ServingSizeG is { } grams
            ? MealPlanFigures.PortionFromGrams(grams, newNutrition.ServingSizeG)
            : 1.00m;
        if (portion is null)
        {
            return UseCaseError.Invalid(
                "servingSizeG",
                $"Khối lượng phải từ {newNutrition.ServingSizeG / 10} đến "
                + $"{newNutrition.ServingSizeG * 5} gam (0,1 đến 5 suất của "
                + "món này)");
        }

        // THE F1 SAFETY FILTER, asked of the one layer that implements it.
        // A single-food candidate set: the answer is either a score, which
        // means this user may eat it, or `NO_SCOREABLE_CANDIDATE`, which
        // means they may not. Checking the condition rules here instead
        // would be a second implementation of the filter that decides
        // whether someone with gout is served offal.
        var allowed = await ml.PredictAsync(
            new MlPredictRequest
            {
                UserId = uid,
                CandidateFoodIds = [newFoodId],
                ContextMealType = item.MealType,
            },
            ct);
        if (!allowed.Ok)
        {
            return allowed.Failure!.Kind is MlFailureKind.NoScoreableCandidate
                ? Unsuitable()
                : ItemAccess.Report(allowed.Failure!, log);
        }

        var score = allowed.Required.Scores
            .FirstOrDefault(s => s.FoodId == newFoodId);
        if (score is null)
        {
            // Scored successfully, but this food is not in the answer — it
            // is in `skippedFoodIds`, which is the F1 filter having removed
            // it. A `200` whose body omits the food is still the safety
            // layer saying no.
            return Unsuitable();
        }

        var now = Clock.Now;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            item.Status = MealItemStatus.Replaced;
            item.ReplacedByFoodId = newFoodId;
            item.ReplacedAt = now;

            plans.AddItem(new MealPlanItems
            {
                Id = Guid.NewGuid().ToString(),
                MealPlanId = plan!.Id,
                FoodId = newFoodId,
                MealType = item.MealType,
                PortionMultiplier = portion.Value,
                PredictedScore = Math.Round(
                    (decimal)score.Score, 4, MidpointRounding.AwayFromZero),
                Status = MealItemStatus.Suggested,
                // NULL, not the old dish's δ. The 70-30 measurement counts
                // servings the SYSTEM drew from the noised vector; this one
                // the user picked by hand, and copying δ across would credit
                // the exploration mechanism with a choice it did not make.
                ExplorationDelta = null,
                Position = item.Position,
                CreatedAt = now,
            });

            await uow.SaveChangesAsync(ct);

            // The day's totals change with the dish, which is why §7.6.5
            // answers with the whole plan rather than the new item.
            await plans.RecomputeActualsAsync(plan, ct);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        log.LogInformation(
            "Plan {PlanId}: {Old} replaced by {New} in {Meal}. This is a "
            + "preference signal — label weight 0.6 in §4.6.",
            plan!.Id, item.FoodId, newFoodId, item.MealType);

        // `calorie_deviation_pct` is GENERATED VIRTUAL, so the new value
        // exists only after a reload.
        await uow.ReloadAsync(plan, ct);

        return await plans.BuildAsync(plan, null, ct);
    }

    private static UseCaseError Unsuitable()
        => new(422, ErrorCode.ValidationFailed,
               "Món này không phù hợp với tình trạng sức khỏe bạn đã khai báo");
}

/// <summary>Mark what happened to a dish — specification §7.6.6.</summary>
public sealed class SetPlanItemStatus(
    IMealPlanRepository plans,
    IUnitOfWork uow,
    ILogger<SetPlanItemStatus> log)
{
    public async Task<UseCaseResult<UpdateItemStatusResponse>> HandleAsync(
        string uid, string id, UpdateItemStatusRequest req,
        CancellationToken ct)
    {
        var status = req.Status!;
        if (!MealItemStatus.ClientSettable.Contains(status))
        {
            // The attribute on the DTO only checks the value is in the
            // column's ENUM. `suggested` and `replaced` pass that and are
            // still refused here: they are statements about what the system
            // did, and §4.6 computes label weights from them.
            return UseCaseError.Invalid(
                "status",
                "Chỉ nhận: "
                + string.Join(" · ", MealItemStatus.ClientSettable));
        }

        var (item, plan, problem) =
            await ItemAccess.LocateAsync(plans, log, id, uid, ct);
        if (problem is { } refusal) return refusal;

        if (item!.Status == MealItemStatus.Replaced)
        {
            return UseCaseError.Invalid(
                "id",
                "Món này đã được thay thế, hãy cập nhật trạng thái của món "
                + "thay thế nó");
        }

        var created = false;
        string? diaryId = null;

        var now = Clock.Now;
        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            item.Status = status;

            if (status == MealItemStatus.Eaten)
            {
                // §7.6.6: marking a dish eaten writes the diary entry too,
                // so the user does not enter the same meal twice.
                var already = await plans.FindDiaryLineAsync(
                    uid, item.FoodId, plan!.PlanDate, item.MealType, ct);

                if (already is null)
                {
                    var entry = new FoodDiary
                    {
                        Id = Guid.NewGuid().ToString(),
                        UserId = uid,
                        FoodId = item.FoodId,
                        AteOn = plan.PlanDate,
                        MealType = item.MealType,
                        // The portion the plan suggested. The user can
                        // correct it from the diary screen (§7.7) — guessing
                        // that they ate exactly what was planned is better
                        // than recording nothing, and it is what they
                        // tapped.
                        PortionMultiplier = item.PortionMultiplier,
                        CreatedAt = now,
                    };
                    plans.AddDiaryLine(entry);
                    created = true;
                    diaryId = entry.Id;
                }
                else
                {
                    diaryId = already.Id;
                }
            }

            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        log.LogInformation(
            "Plan {PlanId}: item {Item} is now '{Status}'{Diary}. "
            + "Preference signal — §4.6.",
            plan!.Id, item.Id, status,
            created ? ", diary entry created" : string.Empty);

        return new UpdateItemStatusResponse
        {
            Id = item.Id,
            Status = item.Status,
            DiaryEntryCreated = created,
            DiaryEntryId = diaryId,
        };
    }
}

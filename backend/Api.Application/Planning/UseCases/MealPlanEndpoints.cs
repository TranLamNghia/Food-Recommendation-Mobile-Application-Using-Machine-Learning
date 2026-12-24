using Api.Abstractions;
using Api.Http;
using Api.Profile;
using Microsoft.Extensions.Logging;

namespace Api.Planning;

/// <summary>Today's plan, or one for a date — specification §7.6.1.</summary>
public sealed class GetPlanByDate(
    IMealPlanRepository plans,
    PlanBuilder builder)
{
    public async Task<UseCaseResult<MealPlanResponse>> HandleAsync(
        string uid, DateOnly? date, bool autoGenerate, CancellationToken ct)
    {
        if (date is not { } day)
        {
            return UseCaseError.Invalid("date", "Thiếu ngày, định dạng YYYY-MM-DD");
        }

        if (await plans.FindByDateAsync(uid, day, ct) is { } plan)
        {
            // `null` violations, not an empty list: nobody checked the
            // thresholds for THIS response.
            return await plans.BuildAsync(plan, null, ct);
        }

        if (!autoGenerate)
        {
            return UseCaseError.NotFound("Chưa có thực đơn cho ngày này");
        }

        return await builder.GenerateAsync(
            uid, day, PlanBuilder.DefaultExplorationRatio, ct);
    }
}

/// <summary>One plan by id — specification §7.6.3.</summary>
public sealed class GetPlanById(IMealPlanRepository plans)
{
    public async Task<UseCaseResult<MealPlanResponse>> HandleAsync(
        string uid, string id, CancellationToken ct)
    {
        var plan = await plans.FindAsync(id, ct);
        if (plan is null)
        {
            return UseCaseError.NotFound("Không tìm thấy thực đơn");
        }
        if (plan.UserId != uid)
        {
            // 403 and not 404 — §7.6.3 is explicit: the plan exists, it is
            // simply not this user's. A 404 here would be the more private
            // answer, but the specification chose the honest one, and the id
            // is a UUID that cannot be guessed anyway.
            return UseCaseError.Forbidden(
                "Thực đơn này không thuộc tài khoản của bạn");
        }
        return await plans.BuildAsync(plan, null, ct);
    }
}

/// <summary>Generate a plan — specification §7.6.2.</summary>
public sealed class GeneratePlan(
    IMealPlanRepository plans,
    IUnitOfWork uow,
    PlanBuilder builder,
    ILogger<GeneratePlan> log)
{
    public async Task<UseCaseResult<MealPlanResponse>> HandleAsync(
        string uid, GeneratePlanRequest req, CancellationToken ct)
    {
        var day = req.PlanDate!.Value;

        if (req.MealTypes is { } requested)
        {
            var unknown = requested
                .Where(m => !Enums.MealType.Contains(m))
                .ToList();
            if (unknown.Count > 0)
            {
                return UseCaseError.Invalid(
                    "mealTypes", "Bữa không hợp lệ: " + string.Join(", ", unknown));
            }

            // One meal at a time has its own endpoint, because it is a
            // different operation: it rebuilds a meal INSIDE an existing
            // day, so the day stays the unit the ±10 % is measured over.
            if (requested.Distinct().Count() != Enums.MealType.Length)
            {
                return UseCaseError.Invalid(
                    "mealTypes",
                    "Sinh cả bốn bữa thì gọi endpoint này; sinh lại một bữa "
                    + "thì gọi POST /meal-plans/{id}/meals/{mealType}, vì "
                    + "một bữa chỉ sinh được bên trong thực đơn của ngày");
            }
        }

        var existing = await plans.FindByDateAsync(uid, day, ct);
        if (existing is not null)
        {
            if (!req.Regenerate)
            {
                return new UseCaseError(
                    409, ErrorCode.MealPlanExists, "Đã có thực đơn cho ngày này");
            }

            // HOW MUCH OF THE DAY IS STILL THE SYSTEM'S TO DECIDE. The scope
            // follows the state of the day: regenerating a day with eaten
            // dishes in it must not plan a second whole day on top of what
            // was already eaten.
            var eatenMeals = await plans.EatenMealTypesAsync(existing.Id, ct);

            if (eatenMeals.Count > 0)
            {
                var untouched = Enums.MealType
                    .Where(m => !eatenMeals.Contains(m))
                    .ToList();

                if (untouched.Count == 0)
                {
                    // Every meal has something eaten in it. There is no part
                    // of the day left to plan.
                    return UseCaseError.Clash(
                        "regenerate",
                        "Hãy bỏ đánh dấu đã ăn ở bữa muốn đổi, hoặc đổi từng "
                        + "món bằng chức năng thay thế món",
                        "Cả bốn bữa hôm nay đều đã có món được đánh dấu là "
                        + "đã ăn, nên không còn phần nào để sinh lại");
                }

                log.LogInformation(
                    "Plan {PlanId} of {Day} for {User}: {Eaten} already has "
                    + "eaten dishes, so the regenerate rebuilds {Untouched} "
                    + "only and the day is measured around what was eaten.",
                    existing.Id, day, uid, string.Join("+", eatenMeals),
                    string.Join("+", untouched));

                return await builder.RebuildMealsAsync(existing, untouched, ct);
            }

            // Nothing eaten: the whole day is still the system's to decide.
            //
            // `ON DELETE CASCADE` on `meal_plan_items.meal_plan_id` takes the
            // dishes with it. Deliberate: the old plan's `kept`/`replaced`
            // rows are preference signals, and regenerating discards them —
            // which is why `regenerate` is not the default.
            plans.Remove(existing);
            await uow.SaveChangesAsync(ct);
            log.LogInformation(
                "Regenerated the plan of {Day} for {User}: the previous plan "
                + "{PlanId} and its items were deleted.",
                day, uid, existing.Id);
        }

        return await builder.GenerateAsync(
            uid, day,
            req.ExplorationRatio ?? PlanBuilder.DefaultExplorationRatio, ct);
    }
}

/// <summary>Rebuild one meal of a day — specification §7.6.2b.</summary>
public sealed class RegenerateMeal(
    IMealPlanRepository plans,
    PlanBuilder builder)
{
    public async Task<UseCaseResult<MealPlanResponse>> HandleAsync(
        string uid, string id, string mealType, CancellationToken ct)
    {
        if (!Enums.MealType.Contains(mealType))
        {
            return UseCaseError.Invalid(
                "mealType",
                "Bữa không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.MealType));
        }

        var plan = await plans.FindAsync(id, ct);
        if (plan is null)
        {
            return UseCaseError.NotFound("Không tìm thấy thực đơn");
        }
        if (plan.UserId != uid)
        {
            return UseCaseError.Forbidden(
                "Thực đơn này không thuộc tài khoản của bạn");
        }

        var ofMeal = await plans.ItemsOfMealsAsync(plan.Id, [mealType], ct);
        if (ofMeal.Any(i => i.Status == MealItemStatus.Eaten))
        {
            // `409`, not `400`: the request is well formed and the state of
            // the resource is what refuses it.
            return UseCaseError.Clash(
                "mealType",
                "Hãy bỏ đánh dấu đã ăn, hoặc đổi từng món bằng chức năng "
                + "thay thế món",
                "Bữa này đã có món được đánh dấu là đã ăn, nên không sinh "
                + "lại được");
        }

        return await builder.RebuildMealsAsync(plan, [mealType], ct);
    }
}

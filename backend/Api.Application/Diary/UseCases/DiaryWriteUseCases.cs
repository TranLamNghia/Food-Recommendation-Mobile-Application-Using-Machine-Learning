using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Planning;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Diary;

/// <summary>Shared refusals of §7.7.</summary>
public static class DiaryRules
{
    /// <summary>
    /// The portion as a multiple of the food's standard serving, or
    /// <c>null</c> when the grams asked for fall outside
    /// <c>chk_diary_portion</c>. Omitting the grams means one serving.
    /// </summary>
    public static decimal? Portion(int? grams, FoodNutrition nutrition)
        => grams is { } g
            ? MealPlanFigures.PortionFromGrams(g, nutrition.ServingSizeG)
            : 1.00m;

    public static string GramRange(FoodNutrition n)
        => $"Khối lượng phải từ {n.ServingSizeG / 10} đến "
            + $"{n.ServingSizeG * 5} gam (0,1 đến 5 suất của món này)";

    /// <summary>
    /// Finds the line and refuses anything that is not this user's.
    ///
    /// <para><c>403</c> rather than <c>404</c> for someone else's line, which
    /// is §7.6.3's choice. The id is a UUID, so confirming that it exists
    /// tells an attacker nothing they could act on.</para>
    /// </summary>
    public static async Task<(FoodDiary? Entry, UseCaseError? Error)>
        LocateAsync(
            IDiaryRepository diary, string id, string uid, CancellationToken ct)
    {
        var entry = await diary.FindAsync(id, ct);
        if (entry is null)
        {
            return (null, UseCaseError.NotFound("Không tìm thấy dòng nhật ký"));
        }
        if (entry.UserId != uid)
        {
            return (null, UseCaseError.Forbidden(
                "Dòng nhật ký này không thuộc tài khoản của bạn"));
        }
        return (entry, null);
    }

    /// <summary>The refusal when a rating has locked the line, if it has.</summary>
    public static async Task<UseCaseError?> LockedAsync(
        IDiaryRepository diary, string uid, FoodDiary entry,
        CancellationToken ct)
    {
        var rated = await diary.RatedAtOrAfterAsync(
            uid, entry.FoodId, entry.CreatedAt, ct);
        return rated is not { } at
            ? null
            : UseCaseError.Clash(
                "id",
                "Hãy xóa đánh giá trước nếu muốn sửa hoặc bỏ dòng nhật ký này",
                $"Bạn đã đánh giá món này lúc {at:HH:mm 'ngày' dd/MM/yyyy}, "
                + "nên dòng nhật ký được giữ lại");
    }
}

/// <summary>Read the diary — specification §7.7.1.</summary>
public sealed class ListDiary(IDiaryViewReader view)
{
    public const int MaxRangeDays = 90;

    public async Task<UseCaseResult<FoodDiaryResponse>> HandleAsync(
        string uid, DateOnly? from, DateOnly? to, string? mealType,
        CancellationToken ct)
    {
        if (from is not { } start)
        {
            return UseCaseError.Invalid("from", "Thiếu ngày bắt đầu");
        }
        if (to is not { } end)
        {
            return UseCaseError.Invalid("to", "Thiếu ngày kết thúc");
        }
        if (end < start)
        {
            return UseCaseError.Invalid(
                "to", "Ngày kết thúc phải từ ngày bắt đầu trở đi");
        }
        if (end.DayNumber - start.DayNumber > MaxRangeDays)
        {
            return UseCaseError.Invalid(
                "to", $"Khoảng xem tối đa {MaxRangeDays} ngày");
        }
        if (mealType is not null && !Profile.Enums.MealType.Contains(mealType))
        {
            return UseCaseError.Invalid(
                "mealType",
                "Bữa không hợp lệ, phải là một trong: "
                + string.Join(" · ", Profile.Enums.MealType));
        }
        return await view.RangeAsync(uid, start, end, mealType, ct);
    }
}

/// <summary>Record something eaten — specification §7.7.2.</summary>
public sealed class AddDiaryEntry(
    IDiaryRepository diary,
    IDiaryViewReader view,
    IUnitOfWork uow,
    ILogger<AddDiaryEntry> log)
{
    public async Task<UseCaseResult<DiaryEntryDto>> HandleAsync(
        string uid, CreateDiaryEntryRequest req, CancellationToken ct)
    {
        var ateOn = req.AteOn!.Value;
        if (ateOn > Clock.Today)
        {
            // One clock, Asia/Ho_Chi_Minh — `Clock.Today`, not
            // `DateTime.UtcNow`, which between midnight and 07:00 would call
            // the user's own evening a future date and refuse it.
            return UseCaseError.Invalid(
                "ateOn", "Không ghi nhật ký cho ngày chưa tới");
        }

        var foodId = req.FoodId!;
        var mealType = req.MealType!;

        var nutrition = await diary.NutritionAsync(foodId, ct);
        if (nutrition is null)
        {
            // Either the food does not exist, or it exists with no
            // composition row. Both are `404` and the message says which,
            // because the second is a hole in the catalogue and a user who
            // reports it precisely is doing the project a favour.
            return UseCaseError.NotFound(
                await diary.FoodExistsAsync(foodId, ct)
                    ? "Món này chưa có số liệu dinh dưỡng nên chưa ghi được "
                      + "vào nhật ký"
                    : "Không tìm thấy món ăn");
        }

        var portion = DiaryRules.Portion(req.ServingSizeG, nutrition);
        if (portion is null)
        {
            return UseCaseError.Invalid(
                "servingSizeG", DiaryRules.GramRange(nutrition));
        }

        // ONE LINE PER (day, meal, food). §8.4 counts a planned dish as
        // eaten by joining on exactly those four columns, so a second row
        // would count one meal twice in the compliance figure. Eating two
        // servings is a portion, not a second line.
        if (await diary.HasLineAsync(uid, foodId, ateOn, mealType, null, ct))
        {
            return UseCaseError.Clash(
                "foodId",
                "Hãy sửa khẩu phần của dòng đã có thay vì thêm dòng mới",
                "Món này đã có trong nhật ký của bữa đó");
        }

        var entry = new FoodDiary
        {
            Id = Guid.NewGuid().ToString(),
            UserId = uid,
            FoodId = foodId,
            AteOn = ateOn,
            MealType = mealType,
            PortionMultiplier = portion.Value,
            CreatedAt = Clock.Now,
        };
        diary.Add(entry);
        await uow.SaveChangesAsync(ct);

        log.LogInformation(
            "Diary {Entry}: {Food} eaten at {Meal} on {Day}. Preference "
            + "signal — label weight 0.9 in §4.6.",
            entry.Id, foodId, mealType, ateOn);

        var v = await view.ReadAsync(uid, [entry], ateOn, ateOn, ct);
        return v.Entry(entry);
    }
}

/// <summary>Correct a line — specification §7.7.3.</summary>
public sealed class UpdateDiaryEntry(
    IDiaryRepository diary,
    IDiaryViewReader view,
    IUnitOfWork uow)
{
    public async Task<UseCaseResult<DiaryEntryDto>> HandleAsync(
        string uid, string id, UpdateDiaryEntryRequest req,
        CancellationToken ct)
    {
        var (entry, problem) = await DiaryRules.LocateAsync(diary, id, uid, ct);
        if (problem is { } refusal) return refusal;
        if (await DiaryRules.LockedAsync(diary, uid, entry!, ct) is { } locked)
        {
            return locked;
        }

        // `foodId` and `ateOn` may be echoed back, and must match. Changing
        // the food in place would carry an existing rating over to a dish
        // the user never rated; changing the day would move the eating to a
        // day whose plan and whose energy limits are different ones.
        if (req.FoodId is { Length: > 0 } food && food != entry!.FoodId)
        {
            return UseCaseError.Invalid(
                "foodId",
                "Không đổi được món của một dòng nhật ký, hãy xóa dòng này "
                + "và ghi lại món đúng");
        }
        if (req.AteOn is { } day && day != entry!.AteOn)
        {
            return UseCaseError.Invalid(
                "ateOn",
                "Không đổi được ngày của một dòng nhật ký, hãy xóa dòng này "
                + "và ghi lại vào ngày đúng");
        }

        var mealType = req.MealType ?? entry!.MealType;

        if (req.ServingSizeG is { } grams)
        {
            var nutrition = await diary.NutritionAsync(entry!.FoodId, ct);
            if (nutrition is null)
            {
                return UseCaseError.NotFound(
                    "Món này chưa có số liệu dinh dưỡng nên không đổi được "
                    + "khẩu phần");
            }
            var portion = DiaryRules.Portion(grams, nutrition);
            if (portion is null)
            {
                return UseCaseError.Invalid(
                    "servingSizeG", DiaryRules.GramRange(nutrition));
            }
            entry.PortionMultiplier = portion.Value;
        }

        if (mealType != entry!.MealType)
        {
            if (await diary.HasLineAsync(
                    uid, entry.FoodId, entry.AteOn, mealType, entry.Id, ct))
            {
                return UseCaseError.Clash(
                    "mealType",
                    "Bữa đó đã có món này trong nhật ký",
                    "Món này đã có trong nhật ký của bữa đó");
            }
            entry.MealType = mealType;
        }

        await uow.SaveChangesAsync(ct);

        var v = await view.ReadAsync(
            uid, [entry], entry.AteOn, entry.AteOn, ct);
        return v.Entry(entry);
    }
}

/// <summary>
/// Take a line back — specification §7.7.4.
///
/// <para>Undoes a mistaken "eaten", or deletes a line the user typed in.
/// Which one it is depends on whether the dish was in the plan for that day
/// and meal: if it was, taking the line back <b>hands the dish back to the
/// plan</b> — the <c>meal_plan_items</c> row goes from <c>eaten</c> to
/// <c>suggested</c> and reappears on the plan screen.</para>
/// </summary>
public sealed class DeleteDiaryEntry(
    IDiaryRepository diary,
    IUnitOfWork uow,
    ILogger<DeleteDiaryEntry> log)
{
    public async Task<UseCaseResult<bool>> HandleAsync(
        string uid, string id, CancellationToken ct)
    {
        var (entry, problem) = await DiaryRules.LocateAsync(diary, id, uid, ct);
        if (problem is { } refusal) return refusal;
        if (await DiaryRules.LockedAsync(diary, uid, entry!, ct) is { } locked)
        {
            return locked;
        }

        var planned = await diary.PlannedEatenAsync(
            uid, entry!.AteOn, entry.MealType, entry.FoodId, ct);

        await using (var tx = await uow.BeginTransactionAsync(ct))
        {
            foreach (var item in planned)
            {
                item.Status = MealItemStatus.Suggested;
            }
            diary.Remove(entry);
            await uow.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        log.LogInformation(
            "Diary {Entry} removed. {Returned}",
            entry.Id,
            planned.Count > 0
                ? $"{planned.Count} planned dish(es) returned to 'suggested'"
                : "It was not in the plan, so nothing was returned.");

        return true;
    }
}

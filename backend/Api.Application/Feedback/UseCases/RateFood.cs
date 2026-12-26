using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Ml;
using Api.Time;
using Microsoft.Extensions.Logging;

namespace Api.Feedback;

/// <summary>
/// Send a rating — specification §7.8.1.
/// </summary>
///
/// <remarks>
/// <para>This is the most trustworthy signal the system has, sample weight
/// <b>1.0</b> in §4.6, and the two conditions below are what earns that
/// weight. A rating is only accepted for a dish that <b>was in one of the
/// user's own plans</b> and <b>is in their diary</b>: the first stops a user
/// scrolling the catalogue and starring food the system never suggested, the
/// second stops them starring a dish they skipped or swapped away.</para>
///
/// <para><b>Rating the same dish again is allowed.</b> There is no unique key
/// on <c>(user_id, food_id)</c> and this writes a new row every time, because
/// taste changes: five stars today and two stars in three months are two
/// facts, not a correction.</para>
///
/// <para><b>Unless it is the same request twice.</b> A caller that can be
/// retried passes its own <c>entryId</c>, the same one each time, and the
/// primary key refuses the second row with a
/// <see cref="WriteConflictException"/> for that caller to handle.</para>
/// </remarks>
public sealed class RateFood(
    IFeedbackReader reader,
    IFeedbackRepository feedbacks,
    IUnitOfWork uow,
    IMlClient ml,
    ILogger<RateFood> log)
{
    public async Task<UseCaseResult<FeedbackResponse>> HandleAsync(
        string uid, CreateFeedbackRequest req, CancellationToken ct,
        string? entryId = null)
    {
        var foodId = req.FoodId!;
        if (await reader.FoodBriefAsync(foodId, ct) is not { } food)
        {
            return UseCaseError.NotFound("Không tìm thấy món ăn");
        }

        var wasSuggested = await reader.WasSuggestedAsync(uid, foodId, ct);
        var wasEaten = await reader.WasEatenAsync(uid, foodId, ct);
        if (!wasSuggested || !wasEaten)
        {
            // One message for both halves, as §7.8.1 writes it. Telling the
            // user which half failed would describe the mechanism rather
            // than what to do, and the app is meant to have hidden the
            // button in the first place.
            log.LogInformation(
                "Rating refused for {User} on {Food}: suggested={Suggested}, "
                + "eaten={Eaten}.",
                uid, foodId, wasSuggested, wasEaten);
            return new UseCaseError(
                409, ErrorCode.FeedbackNotAllowed,
                "Chỉ được đánh giá món đã có trong thực đơn và đã ghi vào "
                + "nhật ký ăn uống");
        }

        var entry = new Feedbacks
        {
            Id = entryId ?? Guid.NewGuid().ToString(),
            UserId = uid,
            FoodId = foodId,
            Rating = (byte)req.Rating!.Value,
            // An empty comment is stored as NULL, not as "". The column is
            // nullable precisely so that "said nothing" and "said nothing in
            // particular" are not the same row.
            Comment = string.IsNullOrWhiteSpace(req.Comment)
                ? null
                : req.Comment.Trim(),
            CreatedAt = Clock.Now,
        };
        feedbacks.Add(entry);
        await uow.SaveChangesAsync(ct);

        // SAVED FIRST, REBUILT SECOND, and the rebuild is allowed to fail.
        // The ML service reads the row over its own connection, so it has to
        // be committed before the call — and a rating is the user's, not the
        // model's: losing it because a service was down would be the wrong
        // way round. `profileUpdated` reports what actually happened.
        var rebuilt = await ml.RebuildProfileAsync(uid, ct);
        if (!rebuilt.Ok)
        {
            log.LogWarning(
                "Rating {Id} by {User} on {Food} is stored, but the "
                + "preference vector was not rebuilt, so the next plan uses "
                + "the vector as it was. {Detail}",
                entry.Id, uid, foodId, rebuilt.Failure!.Detail);
        }
        else
        {
            log.LogInformation(
                "Rating {Id}: {Stars} star(s) on {Food} by {User}. Vector "
                + "rebuilt from {Signals} signals, stage {Stage}. Label "
                + "weight 1.0 in §4.6.",
                entry.Id, entry.Rating, foodId, uid,
                rebuilt.Value!.NSignals, rebuilt.Value!.Stage);
        }

        return new FeedbackResponse
        {
            Id = entry.Id,
            FoodId = entry.FoodId,
            FoodName = food.Name,
            Rating = entry.Rating,
            Comment = entry.Comment,
            CreatedAt = entry.CreatedAt,
            ProfileUpdated = rebuilt.Ok,
        };
    }
}

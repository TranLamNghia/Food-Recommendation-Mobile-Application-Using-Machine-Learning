using Api.Abstractions;

namespace Api.Feedback;

/// <summary>What I have rated — specification §7.8.2.</summary>
public sealed class ListMyRatings(IFeedbackReader reader)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public async Task<UseCaseResult<FeedbackPageResponse>> HandleAsync(
        string uid, string? foodId, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1)
        {
            return UseCaseError.Invalid("page", "Số trang phải từ 1");
        }
        if (pageSize is < 1 or > MaxPageSize)
        {
            return UseCaseError.Invalid(
                "pageSize",
                $"Số đánh giá mỗi trang phải từ 1 đến {MaxPageSize}");
        }
        return await reader.MineAsync(uid, foodId, page, pageSize, ct);
    }
}

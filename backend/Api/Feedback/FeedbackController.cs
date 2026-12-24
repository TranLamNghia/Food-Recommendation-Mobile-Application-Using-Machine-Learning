using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Feedback;

/// <summary>
/// Star ratings — specification §7.8.
///
/// <para>Transport only. What makes a rating acceptable, and why it is
/// saved before the preference vector is rebuilt, is in
/// <c>Api.Application/Feedback/UseCases</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/feedbacks")]
[Authorize]
public sealed class FeedbackController(
    RateFood rate,
    ListMyRatings mine) : ApiController
{
    public const int DefaultPageSize = ListMyRatings.DefaultPageSize;
    public const int MaxPageSize = ListMyRatings.MaxPageSize;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.8.1 Send a rating ──────────────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Create(
        CreateFeedbackRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await rate.HandleAsync(uid, req, ct),
            StatusCodes.Status201Created);
    }

    // ── 7.8.2 What I have rated ──────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> Mine(
        [FromQuery] string? foodId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await mine.HandleAsync(uid, foodId, page, pageSize, ct));
    }
}

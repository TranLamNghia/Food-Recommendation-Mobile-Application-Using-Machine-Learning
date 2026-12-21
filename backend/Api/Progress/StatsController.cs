using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Progress;

/// <summary>
/// Health progress over a range of days — specification §7.9.1.
///
/// <para>Every figure here is read from what is already stored —
/// <c>food_diary</c>, the plans' target snapshots, <c>body_logs</c> — and
/// none is recomputed from the body as it is today: last month's target was
/// the one taken when last month's plans were built.</para>
/// </summary>
[ApiController]
[Route("api/v1/stats")]
[Authorize]
public sealed class StatsController(GetProgressReport report) : ApiController
{
    /// <summary>§7.9.1's ceiling: <c>to</c> at most 365 days after <c>from</c>.</summary>
    public const int MaxRangeDays = GetProgressReport.MaxRangeDays;

    private string? UserId => User.FindFirst("sub")?.Value;

    [HttpGet("progress")]
    public async Task<IActionResult> Progress(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? groupBy,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await report.HandleAsync(uid, from, to, groupBy, ct));
    }
}

using Api.Shared;
using Api.Http;
using Api.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Admin;

/// <summary>
/// Cohort and catalogue figures — specification §7.11.5 and §7.11.6.
///
/// <para><b>Every number is measured, none is a literal.</b> The
/// specification's example blocks quote <c>totalFoods: 318</c> and
/// <c>spiceCoverage {24, 318}</c>; those were the catalogue of the day it
/// was written. Hard-coding any of them would produce a dashboard that
/// stays confidently wrong after the next data load, which is worse than
/// one that is empty.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/stats")]
[Authorize]
[AdminOnly]
public sealed class AdminStatsController(
    IAdminStatsReader stats) : ApiController
{
    // ── §7.11.5 — people ──────────────────────────────────────────────

    /// <summary><c>GET /admin/stats/users</c>.</summary>
    [HttpGet("users")]
    public async Task<IActionResult> Users(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        CancellationToken ct = default)
    {
        if (from is not null && to is not null && from > to)
        {
            return Invalid("from", "`from` phải trước hoặc bằng `to`");
        }
        return Ok(await stats.UsersAsync(from, to, ct));
    }

    // ── §7.11.6 — the catalogue ───────────────────────────────────────

    /// <summary><c>GET /admin/stats/foods</c>.</summary>
    [HttpGet("foods")]
    public async Task<IActionResult> Foods(CancellationToken ct = default)
        => Ok(await stats.FoodsAsync(ct));
}

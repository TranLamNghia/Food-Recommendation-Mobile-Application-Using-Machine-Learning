using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Diary;

/// <summary>
/// The food diary — specification §7.7.
///
/// <para>Transport only. The rules — one line per (day, meal, food), a
/// rating locking a line, and handing a dish back to the plan when the line
/// goes — are in <c>Api.Application/Diary/UseCases</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/food-diary")]
[Authorize]
public sealed class FoodDiaryController(
    ListDiary list,
    AddDiaryEntry add,
    UpdateDiaryEntry update,
    DeleteDiaryEntry delete,
    GetDiarySummary summary) : ApiController
{
    public const int MaxRangeDays = ListDiary.MaxRangeDays;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.7.1 Read the diary ─────────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? mealType,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await list.HandleAsync(uid, from, to, mealType, ct));
    }

    // ── 7.7.2 Record something eaten ─────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Create(
        CreateDiaryEntryRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await add.HandleAsync(uid, req, ct),
            StatusCodes.Status201Created);
    }

    // ── 7.7.3 Correct a line ─────────────────────────────────────────────

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(
        string id, UpdateDiaryEntryRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await update.HandleAsync(uid, id, req, ct));
    }

    // ── 7.7.4 Take a line back ───────────────────────────────────────────

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(
        string id, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        var result = await delete.HandleAsync(uid, id, ct);
        // `204` in both cases, as §7.7.4 specifies. The app knows which of
        // the two it asked for before it asks, from `fromMealPlan`.
        return result.Error is { } error ? Render(error) : NoContent();
    }

    // ── 7.7.5 The day against its limits ─────────────────────────────────

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(
        [FromQuery] DateOnly? date, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await summary.HandleAsync(uid, date, ct));
    }
}

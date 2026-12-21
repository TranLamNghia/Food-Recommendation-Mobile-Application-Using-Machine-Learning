using Api.Abstractions;
using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Catalogue;

/// <summary>
/// Browsing and looking up foods — specification §7.5.
///
/// <para><b>This file is transport and nothing else.</b> It reads the
/// request, hands it to a use case, and turns the answer into a status code.
/// Every decision — what is valid, when the ML service must be consulted,
/// what order to write two tables in — lives in
/// <c>Api.Application/Catalogue/UseCases</c>, which can be read without
/// knowing that HTTP is involved.</para>
///
/// <para><b>Safety comes from the ML service, always.</b> Both read
/// endpoints ask <c>POST /foods/safety</c> which dishes this user may eat
/// and why not. A third version of the F1 filter written in C# would be the
/// one nothing compares.</para>
///
/// <para>Note on language: <c>message</c> strings are Vietnamese — §2.5's
/// <c>error.message</c>, and §7.5.2's warnings, which users read.</para>
/// </summary>
[ApiController]
[Route("api/v1/foods")]
[Authorize]
public sealed class FoodController(
    SearchFoods search,
    GetFoodDetail detail,
    CreateOwnFood create,
    SetFoodMark marks) : ApiController
{
    public const int DefaultPageSize = SearchFoods.DefaultPageSize;
    public const int MaxPageSize = SearchFoods.MaxPageSize;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.5.1 Search and browse ──────────────────────────────────────────

    [HttpGet]
    public async Task<IActionResult> Search(
        [FromQuery] string? q,
        [FromQuery] string? categoryId,
        [FromQuery] string? mealType,
        [FromQuery] string? dishRole,
        [FromQuery] decimal? maxCalories,
        [FromQuery] string? mark = null,
        [FromQuery] bool excludeUnsafe = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await search.HandleAsync(
            uid,
            new FoodSearchFilters(
                q, categoryId, mealType, dishRole, maxCalories, mark,
                excludeUnsafe, page, pageSize),
            ct));
    }

    // ── 7.5.2 One food in full ───────────────────────────────────────────

    [HttpGet("{id}")]
    public async Task<IActionResult> Detail(
        string id, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await detail.HandleAsync(
            id, uid, safetyRequired: true, ct));
    }

    // ── 7.5.3 A dish of one's own ────────────────────────────────────────

    [HttpPost]
    public async Task<IActionResult> Create(
        CreateFoodRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(
            await create.HandleAsync(uid, req, ct),
            StatusCodes.Status201Created);
    }

    // ── 7.5.4 Bookmark a dish, or ask for it not to be suggested ─────────

    [HttpPut("{id}/mark")]
    public async Task<IActionResult> SetMark(
        string id,
        [FromBody] FoodMarkRequest? body,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await marks.HandleAsync(uid, id, body?.Kind, ct));
    }
}

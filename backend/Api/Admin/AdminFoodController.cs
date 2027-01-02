using Api.Shared;
using Api.Catalogue;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Admin;

/// <summary>
/// Reading and correcting the shared catalogue — specification §7.11.1 and
/// §7.11.2.
///
/// <para><b>Why an administrator needs this at all.</b> The catalogue is
/// loaded from recipe files by <c>tools/data/load_foods.py</c>, and that is the
/// right way to add dishes in bulk. What it cannot do is fix one wrong
/// figure found in use: a sodium value that excludes every hypertensive
/// user from a dish they could eat, or a missing <c>fiber_g</c> that makes
/// the F1 filter skip a dish silently. Those are single-record corrections,
/// and they need a path that is not "re-run the loader".</para>
///
/// <para><b>Both endpoints carry <c>[AdminOnly]</c> individually.</b> The
/// attribute is on the class, which covers both, and §7.11 asks for the
/// check at the controller layer rather than as a global default — see
/// <see cref="AdminOnlyAttribute"/> for why that is the opposite choice from
/// <c>ActiveAccountFilter</c>.</para>
///
/// <para><b>What this controller deliberately cannot do: delete.</b> Eight
/// tables reference <c>foods</c>, including <c>food_diary</c> and
/// <c>ml_training_samples</c>. A hard delete would remove meals people
/// recorded eating and rows belonging to a frozen
/// <c>dataset_version</c> — the figures Chapter 3 quotes would stop
/// reproducing. Retiring a dish is <c>isActive = false</c>, and that is the
/// whole of it.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/foods")]
[Authorize]
[AdminOnly]
public sealed class AdminFoodController(
    ListCatalogue list,
    AddCatalogueFood add,
    EditCatalogueFood edit) : ApiController
{
    public const int DefaultPageSize = ListCatalogue.DefaultPageSize;
    public const int MaxPageSize = ListCatalogue.MaxPageSize;

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── §7.11.1 — the list ────────────────────────────────────────────

    /// <summary><c>GET /admin/foods</c> — the catalogue, filtered for editing.</summary>
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? q = null,
        [FromQuery] string? categoryId = null,
        [FromQuery] string? dishRole = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] bool? hasMissingNutrition = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
        => Render(await list.HandleAsync(
            q, categoryId, dishRole, isActive, hasMissingNutrition,
            page, pageSize, ct));

    // ── §7.11.9 — adding a dish to the shared catalogue ───────────────

    /// <summary>
    /// <c>POST /admin/foods</c> — a new dish in the shared catalogue.
    ///
    /// <para><b>There is deliberately no delete.</b> Seven tables point at
    /// <c>foods</c> with <c>ON DELETE CASCADE</c> — including
    /// <c>food_diary</c> and <c>meal_plan_items</c> — so removing a dish
    /// would erase it from the eating history of everyone who ever ate it.
    /// Retiring a dish is <c>isActive = false</c> through §7.11.2.</para>
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create(
        AdminCreateFoodRequest req, CancellationToken ct = default)
        => Render(
            await add.HandleAsync(UserId ?? "", req, ct),
            StatusCodes.Status201Created);

    // ── §7.11.2 — the edit ────────────────────────────────────────────

    /// <summary><c>PUT /admin/foods/{id}</c> — correct one dish.</summary>
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(
        string id,
        AdminFoodUpdateRequest req,
        CancellationToken ct = default)
        => Render(await edit.HandleAsync(UserId ?? "", id, req, ct));
}

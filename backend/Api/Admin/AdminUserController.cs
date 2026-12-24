using Api.Shared;
using Api.Http;
using Api.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Admin;

/// <summary>
/// Listing accounts and locking them — specification §7.11.3 and §7.11.4.
///
/// <para><b>There is no delete endpoint, and that is a decision rather than
/// an omission.</b> Eleven tables reference <c>users</c> with
/// <c>ON DELETE CASCADE</c>, and one of them is
/// <c>ml_training_samples</c>. Deleting a person therefore removes rows from
/// a <c>dataset_version</c> that has already been frozen and trained on:
/// <c>ml_models.n_train</c> stops matching the data behind it, and every
/// figure in <c>ml_evaluations</c> — the numbers Chapter 3 reports — stops
/// reproducing. Nothing would raise an error. The report would simply cite
/// results nobody can obtain again.</para>
///
/// <para>So locking is a soft delete: <c>is_active = 0</c>, live sessions
/// revoked, sign-in refused with <c>403 ACCOUNT_DISABLED</c>. A genuine
/// erasure request is handled outside the API, and it has to be followed by
/// building a <b>new</b> <c>dataset_version</c> rather than editing the old
/// one.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/users")]
[Authorize]
[AdminOnly]
public sealed class AdminUserController(
    ListAccounts list,
    SetAccountActive setActive) : ApiController
{
    public const int DefaultPageSize = ListAccounts.DefaultPageSize;
    public const int MaxPageSize = ListAccounts.MaxPageSize;

    private string? CallerId => User.FindFirst("sub")?.Value;

    // ── §7.11.3 — the account list ────────────────────────────────────

    /// <summary><c>GET /admin/users</c>.</summary>
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? role = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? q = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = DefaultPageSize,
        CancellationToken ct = default)
        => Render(await list.HandleAsync(
            role, isActive, stage, q, page, pageSize, ct));

    // ── §7.11.4 — lock or unlock ──────────────────────────────────────

    /// <summary>
    /// <c>PATCH /admin/users/{id}</c> — lock or unlock one account.
    /// </summary>
    [HttpPatch("{id}")]
    public async Task<IActionResult> Patch(
        string id,
        AdminUserPatchRequest req,
        CancellationToken ct = default)
        => Render(await setActive.HandleAsync(CallerId ?? "", id, req, ct));
}

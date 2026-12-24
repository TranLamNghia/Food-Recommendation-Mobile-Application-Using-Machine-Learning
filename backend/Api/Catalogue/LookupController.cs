using Api.Shared;
using Api.Http;
using Api.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Catalogue;

/// <summary>
/// The three lookup dictionaries — specification §7.3.
///
/// <para><b>Why these came after the screens that need them.</b> The
/// implementation order of §10.2 puts them in wave 1, and waves 4 and 5 were
/// built first. The onboarding filter screen takes a list of
/// <c>conditionId</c>s and had no endpoint to obtain them from: an endpoint
/// whose input the client cannot get is not finished. These three close
/// that.</para>
///
/// <para><b>Public on purpose</b> (🌐 in §6). None of the three says anything
/// about a user, and the sign-up flow needs the condition list before an
/// account exists — a user picks their conditions on the way in. So
/// <c>[AllowAnonymous]</c>, which also takes them out of
/// <see cref="ActiveAccountFilter"/>'s reach, since there is no token to look
/// an account up with.</para>
///
/// <para><b>No paging.</b> 13 conditions, 12 categories, 13 tags. A page
/// parameter on a list that cannot grow past a screenful is a parameter every
/// client has to handle for nothing.</para>
///
/// <para>Note on language: every row returned is Vietnamese free text out of
/// the database (<c>conditions.name_vi</c>, <c>food_categories.name</c>,
/// <c>tags.name_vi</c>) and goes to the screen as it stands.
/// <c>conditionType</c> and <c>tagType</c> are ENUM codes and are never
/// translated here — the app does that right before the UI.</para>
/// </summary>
[ApiController]
[Route("api/v1")]
[AllowAnonymous]
public sealed class LookupController(ILookupReader lookup) : ApiController
{
    // ── 7.3.1 The condition dictionary ───────────────────────────────────

    [HttpGet("conditions")]
    public async Task<IActionResult> Conditions(
        [FromQuery] string? type, CancellationToken ct = default)
    {
        // Refused rather than ignored. A client sending `type=desease` would
        // otherwise get the whole list back and show it as filtered, and the
        // user would see conditions they had just excluded.
        if (type is not null && !Enums.ConditionType.Contains(type))
        {
            return Invalid(
                "type",
                "Loại bệnh lý không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.ConditionType));
        }
        return Ok(await lookup.ConditionsAsync(type, ct));
    }

    // ── 7.3.2 The food categories ────────────────────────────────────────

    [HttpGet("food-categories")]
    public async Task<IActionResult> FoodCategories(
        CancellationToken ct = default)
        => Ok(await lookup.FoodCategoriesAsync(ct));

    // ── 7.3.3 The tag dictionary ─────────────────────────────────────────

    [HttpGet("tags")]
    public async Task<IActionResult> Tags(
        [FromQuery] string? type, CancellationToken ct = default)
    {
        if (type is not null && !Enums.TagType.Contains(type))
        {
            return Invalid(
                "type",
                "Loại nhãn không hợp lệ, phải là một trong: "
                + string.Join(" · ", Enums.TagType));
        }
        return Ok(await lookup.TagsAsync(type, ct));
    }
}

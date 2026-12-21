using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Progress;

/// <summary>
/// Weighings — specification §7.10.1.
///
/// <para>Transport only. Whether the profile's current weight follows this
/// weighing, and the Step 1 recompute that goes with it, are
/// <c>WeightHistory</c> in the application layer.</para>
/// </summary>
[ApiController]
[Route("api/v1/body-logs")]
[Authorize]
public sealed class BodyLogController(LogWeight log) : ApiController
{
    private string? UserId => User.FindFirst("sub")?.Value;

    [HttpPost]
    public async Task<IActionResult> Log(
        BodyLogRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        var result = await log.HandleAsync(uid, req, ct);
        if (result.Error is { } error)
        {
            return error.Field is { } field
                ? Invalid(field, error.Message)
                : Fail(error.Status, error.Code, error.Message);
        }
        var written = result.Value!;
        return written.Created
            ? StatusCode(StatusCodes.Status201Created, written.Body)
            : Ok(written.Body);
    }
}

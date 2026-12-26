using Api.Http;
using Api.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Assistant;

/// <summary>
/// Commands in plain Vietnamese — specification §7.12.
///
/// <para>Transport only. What may be done, what has to be confirmed and what
/// makes a retry harmless are in <c>Api.Application/Assistant</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/ai")]
[Authorize]
public sealed class AssistantController(
    RunTextCommand run,
    RunVoiceCommand voice) : ApiController
{
    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.12.1 A command, or the confirmation of one ─────────────────────

    [HttpPost("text-command")]
    public async Task<IActionResult> TextCommand(
        TextCommandRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await run.HandleAsync(uid, req, ct));
    }

    // ── 7.12.2 The same, spoken ──────────────────────────────────────────

    [HttpPost("voice-command")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> VoiceCommand(
        IFormFile? audio, [FromForm] string? requestId,
        [FromForm] string? contextToken,
        CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        // Not read into memory first and measured afterwards.
        if (audio?.Length > VoiceClip.MaxBytes)
        {
            return Invalid("audio", "Đoạn ghi âm quá dài");
        }
        using var clip = new MemoryStream();
        if (audio is not null)
        {
            await audio.CopyToAsync(clip, ct);
        }
        return Render(await voice.HandleAsync(
            uid, requestId, clip.ToArray(), ct, contextToken));
    }
}

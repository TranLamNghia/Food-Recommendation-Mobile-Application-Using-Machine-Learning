using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Api.Auth;

/// <summary>
/// The three password endpoints — specification §7.1.5 through §7.1.7.
///
/// <para>Beside <see cref="AuthController"/> under the same route rather than
/// inside it: those four endpoints issue tokens, these three take them away,
/// and the two files read more easily apart.</para>
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public sealed class PasswordController(
    RequestResetCode forgot,
    ResetPassword reset,
    ChangePassword change) : ApiController
{
    /// <summary>How long a reset code lives.</summary>
    public static readonly TimeSpan CodeLifetime = ResetFlow.CodeLifetime;

    /// <summary>How many codes one account may be issued per window.</summary>
    public const int CodesPerWindow = ResetFlow.CodesPerWindow;

    public const string ForgotPolicy = "forgot-password";
    public const string ResetPolicy = "reset-password";

    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.1.5 Forgot password ────────────────────────────────────────────

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(ForgotPolicy)]
    public async Task<IActionResult> Forgot(
        ForgotPasswordRequest req, CancellationToken ct = default)
        => Render(
            await forgot.HandleAsync(req, ct),
            StatusCodes.Status202Accepted);

    // ── 7.1.6 Reset password ─────────────────────────────────────────────

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(ResetPolicy)]
    public async Task<IActionResult> Reset(
        ResetPasswordRequest req, CancellationToken ct = default)
        => Render(await reset.HandleAsync(req, ct));

    // ── 7.1.7 Change password ────────────────────────────────────────────

    [HttpPut("password")]
    [Authorize]
    public async Task<IActionResult> Change(
        ChangePasswordRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await change.HandleAsync(uid, req, ct));
    }
}

using Api.Shared;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Auth;

/// <summary>
/// The Authentication group — specification §7.1.1 through §7.1.4, and
/// §7.1.8 and §7.1.9.
///
/// <para>These endpoints are wave 1 in the implementation order of
/// §10.2, because every other endpoint needs a token.</para>
///
/// <para>Note on language: every <c>message</c> passed to <see cref="Fail"/>
/// stays in Vietnamese. It is the <c>error.message</c> of specification §2.5,
/// which end users read; the stable string the frontend branches on is
/// <c>error.code</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    RegisterAccount register,
    SignIn signIn,
    SignInWithGoogle google,
    RefreshSession refresh,
    GetMyAccount me,
    RenameAccount rename) : ApiController
{
    private string? UserId => User.FindFirst("sub")?.Value;

    // ── 7.1.1 Register ───────────────────────────────────────────────────

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register(
        RegisterRequest req, CancellationToken ct = default)
        => Render(
            await register.HandleAsync(req, ct),
            StatusCodes.Status201Created);

    // ── 7.1.2 Log in ─────────────────────────────────────────────────────

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(
        LoginRequest req, CancellationToken ct = default)
        => Render(await signIn.HandleAsync(req, ct));

    // ── 7.1.8 Log in with Google ─────────────────────────────────────────

    [HttpPost("google")]
    [AllowAnonymous]
    public async Task<IActionResult> Google(
        GoogleSignInRequest req, CancellationToken ct = default)
        => Render(await google.HandleAsync(req, ct));

    // ── 7.1.9 Link Google to a password account ──────────────────────────

    [HttpPost("google/link")]
    [AllowAnonymous]
    public async Task<IActionResult> LinkGoogle(
        LinkGoogleRequest req, CancellationToken ct = default)
        => Render(await google.LinkAsync(req, ct));

    // ── 7.1.3 Refresh a token ────────────────────────────────────────────

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> Refresh(
        RefreshRequest req, CancellationToken ct = default)
        => Render(await refresh.HandleAsync(req, ct));

    // ── 7.1.4 Account information ────────────────────────────────────────

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await me.HandleAsync(uid, ct));
    }

    // ── Change the account's own details ─────────────────────────────────

    /// <summary>
    /// Renames the account. It answers with the same body as
    /// <c>GET /auth/me</c>, so the client has one shape to parse.
    /// </summary>
    [HttpPut("me")]
    [Authorize]
    public async Task<IActionResult> UpdateMe(
        UpdateAccountRequest req, CancellationToken ct = default)
    {
        if (UserId is not { } uid)
        {
            return Fail(401, ErrorCode.TokenInvalid, "Token thiếu `sub`");
        }
        return Render(await rename.HandleAsync(uid, req, ct));
    }
}

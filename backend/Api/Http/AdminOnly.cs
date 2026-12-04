using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Http;

/// <summary>
/// Requires <c>role = "admin"</c> on the access token — specification
/// §7.11.
///
/// <para><b>Why an attribute and not a global filter.</b>
/// <c>ActiveAccountFilter</c> is global on purpose: it protects every
/// endpoint, and a new endpoint inherits that protection without anybody
/// remembering. This one is the opposite case. The admin group is the
/// <b>only</b> group in the API that reads and writes other people's data,
/// so the rule has to be the exception that is written down at each
/// endpoint rather than a default somebody could silently fall out of. §7.11
/// says exactly that: check at the controller layer, one endpoint at a
/// time.</para>
///
/// <para><b>Two status codes, not one.</b> A request with no token at all
/// gets <c>401</c> from the JwtBearer layer; a request from a signed-in
/// non-admin gets <c>403 ADMIN_REQUIRED</c>. The admin page needs to tell
/// those apart to know whether to offer a sign-in or to say the account
/// lacks the role — the same reason §7.11 spells both out.</para>
///
/// <para><b>The role comes from the token, and the token is signed.</b> It
/// is not re-read from <c>users.role</c> on each request. That means a role
/// granted or revoked in the database takes effect when the access token
/// next rotates, at most an hour. The alternative — a <c>SELECT role</c> per
/// admin request — buys immediacy that nothing here needs, and revoking
/// admin has a faster lever anyway: <c>PATCH /admin/users/{id}</c> disables
/// the account, and <c>ActiveAccountFilter</c> blocks it on the very next
/// request.</para>
///
/// <para><b>A missing <c>role</c> claim counts as <c>user</c></b>, per §2.3.
/// Tokens issued before the claim existed are therefore refused rather than
/// trusted, which is the safe direction.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminOnlyAttribute : Attribute, IAuthorizationFilter
{
    /// <summary>The claim type <c>TokenService</c> writes the role into.</summary>
    public const string RoleClaim = "role";

    /// <summary>The one value that grants access — <c>users.role</c>'s ENUM.</summary>
    public const string AdminRole = "admin";

    public void OnAuthorization(AuthorizationFilterContext ctx)
    {
        // `[AllowAnonymous]` on an admin endpoint would be a contradiction,
        // but checking costs nothing and keeps this filter's behaviour the
        // same as every other one in `Api.Http`.
        var endpoint = ctx.HttpContext.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return;
        }

        // Not authenticated: say nothing and let the JwtBearer layer answer
        // 401 with the right TOKEN_EXPIRED / TOKEN_INVALID code. Returning
        // 403 here would tell an anonymous caller that the endpoint exists
        // and needs a role, when the honest answer is "sign in first".
        if (ctx.HttpContext.User.Identity?.IsAuthenticated is not true)
        {
            return;
        }

        var role = ctx.HttpContext.User.FindFirst(RoleClaim)?.Value;
        if (!string.Equals(role, AdminRole, StringComparison.Ordinal))
        {
            ctx.Result = ApiProblem.Make(
                StatusCodes.Status403Forbidden,
                ErrorCode.AdminRequired,
                "Chức năng này chỉ dành cho tài khoản quản trị",
                ctx.HttpContext.TraceIdentifier);
        }
    }
}

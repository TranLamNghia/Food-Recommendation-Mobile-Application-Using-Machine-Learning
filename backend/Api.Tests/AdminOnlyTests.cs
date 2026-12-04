using System.Security.Claims;
using Api.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace Api.Tests;

/// <summary>
/// The admin role gate — specification §7.11.
///
/// <para>What these tests defend is the <b>split between 401 and 403</b>.
/// It would be easy to answer 403 for everybody who is not an admin,
/// anonymous callers included, and nothing would look broken: the admin page
/// would be refused either way. But then a signed-out administrator sees
/// "your account lacks the role" instead of a sign-in prompt, and has no way
/// to tell that the fix is to log back in. §7.11 names both codes for that
/// reason.</para>
///
/// <para>The other thing under test is that a <b>missing</b> <c>role</c>
/// claim is refused rather than trusted. Access tokens issued before the
/// claim existed carry no role at all, and §2.3 says to treat that as
/// <c>user</c>.</para>
/// </summary>
public class AdminOnlyTests
{
    private const string Trace = "trace-admin-01";

    /// <summary>
    /// A filter context for one request, with whatever claims are given.
    /// <paramref name="claims"/> null means an anonymous caller.
    /// </summary>
    private static AuthorizationFilterContext Context(
        params (string Type, string Value)[]? claims)
    {
        var http = new DefaultHttpContext { TraceIdentifier = Trace };

        if (claims is not null)
        {
            // An identity with an authentication type is what makes
            // `IsAuthenticated` true; without one it is false even with
            // claims attached, which is exactly the anonymous case below.
            var identity = new ClaimsIdentity(
                claims.Select(c => new Claim(c.Type, c.Value)), "TestAuth");
            http.User = new ClaimsPrincipal(identity);
        }

        return new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            []);
    }

    private static ApiError.ErrorBody BodyOf(IActionResult? result)
    {
        var obj = Assert.IsType<ObjectResult>(result);
        var error = Assert.IsType<ApiError>(obj.Value);
        return error.Error;
    }

    /// <summary>An admin passes, and the filter sets no result at all.</summary>
    [Fact]
    public void AdminIsAllowedThrough()
    {
        var ctx = Context(("sub", "u-1"), ("role", "admin"));

        new AdminOnlyAttribute().OnAuthorization(ctx);

        Assert.Null(ctx.Result);
    }

    /// <summary>
    /// A signed-in ordinary user gets 403 with the code the admin page
    /// branches on.
    /// </summary>
    [Fact]
    public void OrdinaryUserGetsForbiddenWithAdminRequired()
    {
        var ctx = Context(("sub", "u-2"), ("role", "user"));

        new AdminOnlyAttribute().OnAuthorization(ctx);

        var obj = Assert.IsType<ObjectResult>(ctx.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, obj.StatusCode);
        var body = BodyOf(ctx.Result);
        Assert.Equal(ErrorCode.AdminRequired, body.Code);
        Assert.Equal(Trace, body.TraceId);
        // The message is read by a person, so it is Vietnamese (§2.5).
        Assert.Contains("quản trị", body.Message);
    }

    /// <summary>
    /// A token with no <c>role</c> claim is treated as <c>user</c>, not
    /// waved through. Tokens issued before the claim existed look exactly
    /// like this.
    /// </summary>
    [Fact]
    public void MissingRoleClaimIsTreatedAsOrdinaryUser()
    {
        var ctx = Context(("sub", "u-3"));

        new AdminOnlyAttribute().OnAuthorization(ctx);

        Assert.Equal(ErrorCode.AdminRequired, BodyOf(ctx.Result).Code);
    }

    /// <summary>
    /// The comparison is exact. <c>"Admin"</c> and <c>" admin"</c> are not
    /// the ENUM value, and a case-insensitive or trimming comparison would
    /// accept a role this database cannot store.
    /// </summary>
    [Theory]
    [InlineData("Admin")]
    [InlineData("ADMIN")]
    [InlineData(" admin")]
    [InlineData("admin ")]
    [InlineData("administrator")]
    [InlineData("")]
    public void RoleMustMatchTheEnumValueExactly(string role)
    {
        var ctx = Context(("sub", "u-4"), ("role", role));

        new AdminOnlyAttribute().OnAuthorization(ctx);

        Assert.Equal(ErrorCode.AdminRequired, BodyOf(ctx.Result).Code);
    }

    /// <summary>
    /// An anonymous caller is left alone, so the JwtBearer layer answers
    /// 401 with its own TOKEN_EXPIRED / TOKEN_INVALID code. This is the
    /// case that is easy to get wrong by answering 403 to everyone.
    /// </summary>
    [Fact]
    public void AnonymousCallerIsLeftToTheAuthenticationLayer()
    {
        var ctx = Context(null);

        new AdminOnlyAttribute().OnAuthorization(ctx);

        Assert.Null(ctx.Result);
    }

    /// <summary>
    /// Claims present but no authentication type: still anonymous as far as
    /// ASP.NET is concerned, so still 401's business. Without this the
    /// filter could be fooled into reading a role off an unauthenticated
    /// principal.
    /// </summary>
    [Fact]
    public void ClaimsOnAnUnauthenticatedPrincipalDoNotGrantAccess()
    {
        var http = new DefaultHttpContext { TraceIdentifier = Trace };
        // No authentication type -> `IsAuthenticated` is false.
        http.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim("role", "admin")]));
        var ctx = new AuthorizationFilterContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            []);

        new AdminOnlyAttribute().OnAuthorization(ctx);

        // Left to the authentication layer, which will not authenticate it.
        Assert.Null(ctx.Result);
    }

    /// <summary>
    /// The constants match <c>users.role</c>'s ENUM and the claim
    /// <c>TokenService</c> writes. A typo in either is a gate that never
    /// opens, or one that never closes.
    /// </summary>
    [Fact]
    public void ConstantsMatchTheSchemaAndTheTokenService()
    {
        Assert.Equal("admin", AdminOnlyAttribute.AdminRole);
        Assert.Equal("role", AdminOnlyAttribute.RoleClaim);
        Assert.Equal("ADMIN_REQUIRED", ErrorCode.AdminRequired);
    }
}

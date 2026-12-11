using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Api.Http;

/// <summary>
/// Tells the OpenAPI document that this API is read with a bearer token.
/// </summary>
///
/// <remarks>
/// <para>Without this the generated document lists every endpoint and
/// says nothing about how to call one. Swagger UI then renders a browsable
/// catalogue with no <b>Authorize</b> button — every "Try it out" comes
/// back `401`, and the page is a picture of an API rather than a way to
/// use one.</para>
///
/// <para>The token is the one <c>POST /auth/login</c> returns, not a key
/// from a configuration file. That is the specification's design and not
/// an accident: every protected endpoint acts on the signed-in user's own
/// data, so the server has to know WHO is calling, not merely that the
/// caller was allowed to.</para>
/// </remarks>
public sealed class BearerSchemeTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        // ── No `servers` list ────────────────────────────────────────
        //
        // The generator fills this in from the incoming request, and
        // behind a TLS-terminating proxy it gets the scheme wrong: the
        // container is spoken to over plain HTTP, so the document
        // announced `http://...` while the page itself was served over
        // HTTPS. The browser then refused to send anything and reported
        // it as a CORS failure, which it was not.
        //
        // `UseForwardedHeaders` is in `Program.cs` and is the right fix
        // for everything else that builds an absolute URL -- the
        // password-reset link above all. It did NOT move this field.
        //
        // So the field goes. Omitted, the OpenAPI default applies: the
        // server is wherever the document was served from. Swagger UI
        // then calls its own origin, which is correct on this machine and
        // correct on the platform, with nothing to configure and nothing
        // to get wrong again.
        document.Servers?.Clear();

        var scheme = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description =
                "Dán accessToken mà POST /auth/login trả về. "
                + "Chỉ dán phần token, Swagger tự thêm chữ Bearer. "
                + "Token sống 1 giờ.",
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = scheme;

        // Applied to the whole document rather than per operation. It is
        // not exactly true -- `/auth/login`, `/auth/register` and the
        // password-reset pair take no token -- but the cost of each is
        // opposite in size. Declared document-wide, the four public
        // endpoints simply ignore a header they were sent. Declared
        // nowhere, all forty-three protected ones are unusable from the
        // page.
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        });

        return Task.CompletedTask;
    }
}

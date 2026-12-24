using Api.Abstractions;
using Api.Http;
using Microsoft.AspNetCore.Mvc;

namespace Api.Shared;

/// <summary>
/// The base every controller in this API sits on, for the one thing they
/// all have to do the same way: fail.
/// </summary>
///
/// <remarks>
/// <para>Before this existed, <c>Fail</c> and <c>Invalid</c> were copied
/// into <b>thirteen</b> controllers — twenty-six near-identical bodies.
/// Eleven copies of <c>Fail</c> were character-for-character the same; two
/// had grown a <c>details</c> parameter the other eleven never got. That
/// is the ordinary life of a copied helper: it stops being one thing.</para>
///
/// <para>The signature here is the <b>superset</b>. <c>Fail(status, code,
/// message)</c> is exactly the eleven-copy version, and the optional
/// <c>details</c> is what Auth and Password had already added for
/// themselves, so no call site changes meaning.</para>
///
/// <para>What this is NOT: a place to put shared business logic. A
/// controller base that grows query helpers becomes the thing every slice
/// depends on and nobody can change. This holds response shapes only —
/// the part that genuinely must be identical everywhere, because a client
/// parses it.</para>
/// </remarks>
public abstract class ApiController : ControllerBase
{
    /// <summary>
    /// A refusal, in the one shape §6 of the specification describes.
    /// </summary>
    ///
    /// <param name="details">
    /// Per-field errors, when the refusal is about the body rather than
    /// about the request as a whole. <c>null</c> for everything else.
    /// </param>
    protected ObjectResult Fail(
        int status, string code, string message,
        List<ApiError.FieldError>? details = null)
        => ApiProblem.Make(
            status, code, message, HttpContext.TraceIdentifier, details);

    /// <summary>
    /// One field of the body is wrong — <c>400 VALIDATION_FAILED</c>.
    /// </summary>
    ///
    /// <remarks>
    /// The message the user reads is always the same sentence; the field
    /// name and the reason go in <c>details</c>, where a form can put them
    /// beside the input that caused them. A refusal that only said
    /// "invalid" in the body would leave the app guessing which box to
    /// mark red.
    /// </remarks>
    protected ObjectResult Invalid(string field, string message)
        => Fail(
            StatusCodes.Status400BadRequest, ErrorCode.ValidationFailed,
            "Dữ liệu gửi lên không hợp lệ",
            [new ApiError.FieldError { Field = field, Message = message }]);

    /// <summary>
    /// Turns a use case's answer into an HTTP response.
    /// </summary>
    ///
    /// <remarks>
    /// <para>The whole of the web layer's job for an endpoint that has a use
    /// case behind it. A <see cref="UseCaseError"/> carrying a field name is
    /// a validation failure and goes out in §2.5's <c>details</c> shape;
    /// anything else is the plain envelope.</para>
    ///
    /// <para><paramref name="success"/> is <c>200</c> unless the endpoint
    /// says otherwise — §7.5.3 answers <c>201</c>, and that choice is the
    /// transport's to make, not the use case's.</para>
    /// </remarks>
    protected IActionResult Render<T>(
        UseCaseResult<T> result, int success = StatusCodes.Status200OK)
    {
        if (result.Error is not { } error)
        {
            return StatusCode(success, result.Value);
        }
        return Render(error);
    }

    /// <summary>The §2.5 envelope for one refusal.</summary>
    protected IActionResult Render(UseCaseError error)
    {
        return error.Field is { } field
            ? Fail(
                error.Status, error.Code, error.Message,
                [new ApiError.FieldError
                {
                    Field = field,
                    Message = error.FieldMessage ?? error.Message,
                }])
            : Fail(error.Status, error.Code, error.Message);
    }
}

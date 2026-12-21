using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Http;

/// <summary>
/// The one error envelope for the whole API — specification §2.5.
///
/// <para>One structure for every error, rather than a type per endpoint. The
/// frontend reads <c>error.code</c> to decide what to do (specification §4
/// states what the frontend should do for each code), so <c>code</c> has to be
/// a stable string, not a Vietnamese sentence — the Vietnamese sentence is
/// <c>message</c>, and editing it must not break the frontend.</para>
/// </summary>
public sealed class ApiError
{
    [JsonPropertyName("error")]
    public ErrorBody Error { get; init; } = new();

    public sealed class ErrorBody
    {
        public string Code { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;

        /// <summary>
        /// Present only on <c>VALIDATION_FAILED</c>; omitted for every other
        /// error.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<FieldError>? Details { get; init; }

        public string TraceId { get; init; } = string.Empty;
    }

    public sealed class FieldError
    {
        public string Field { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
    }
}

/// <summary>Builds an error response in exactly the §2.5 envelope.</summary>
public static class ApiProblem
{
    public static ObjectResult Make(
        int status,
        string code,
        string message,
        string traceId,
        List<ApiError.FieldError>? details = null)
        => new(new ApiError
        {
            Error = new ApiError.ErrorBody
            {
                Code = code,
                Message = message,
                Details = details,
                TraceId = traceId,
            },
        })
        { StatusCode = status };
}

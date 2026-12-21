using Api.Http;

namespace Api.Abstractions;

/// <summary>
/// What a use case answers with: a value, or a refusal.
/// </summary>
///
/// <remarks>
/// <para>A use case cannot return <c>IActionResult</c>. That type belongs to
/// ASP.NET, and <c>Api.Application</c> is built without a reference to it on
/// purpose — the layer describes what the system does, not that a browser is
/// asking. So it answers with this, and the controller turns a
/// <see cref="UseCaseError"/> into the §2.5 envelope.</para>
///
/// <para><b>The status code is still here, and that is deliberate.</b> It
/// would be purer to invent a layer-neutral vocabulary — <c>NotFound</c>,
/// <c>Conflict</c>, <c>Forbidden</c> — and map it to numbers at the edge.
/// But this project's specification §4 pins an exact status and an exact
/// <c>error.code</c> to each failure, the app branches on them, and
/// <c>tools/check/check_docs_sync.py</c> compares them against the
/// documentation. A second vocabulary in between would be one more thing to
/// keep in step, with nothing checking it.</para>
/// </remarks>
public readonly record struct UseCaseResult<T>
{
    private UseCaseResult(T? value, UseCaseError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }
    public UseCaseError? Error { get; }

    public static UseCaseResult<T> Ok(T value) => new(value, null);
    public static UseCaseResult<T> Fail(UseCaseError error) => new(default, error);

    public static implicit operator UseCaseResult<T>(T value) => Ok(value);
    public static implicit operator UseCaseResult<T>(UseCaseError error) => Fail(error);
}

/// <summary>
/// A refusal: the status, the stable code the app branches on, and the
/// Vietnamese sentence a person reads.
/// </summary>
/// <param name="Field">
/// Set only for <c>VALIDATION_FAILED</c>, where §2.5 carries the offending
/// field name alongside the message.
/// </param>
public sealed record UseCaseError(
    int Status,
    string Code,
    string Message,
    string? Field = null)
{
    public static UseCaseError Invalid(string field, string message)
        => new(400, ErrorCode.ValidationFailed, message, field);

    public static UseCaseError NotFound(string message)
        => new(404, ErrorCode.NotFound, message);

    public static UseCaseError Forbidden(string message)
        => new(403, ErrorCode.Forbidden, message);
}

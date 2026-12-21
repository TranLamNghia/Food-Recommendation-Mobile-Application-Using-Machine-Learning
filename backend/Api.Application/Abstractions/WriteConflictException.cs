namespace Api.Abstractions;

/// <summary>
/// A write the database refused — a UNIQUE key, a foreign key, a CHECK.
/// </summary>
///
/// <remarks>
/// <para>Four places need to catch this, and all four are the same story: a
/// check in code said the row was fine, two requests arrived at once, and
/// the database settled it. The code is not wrong to check first — the check
/// is what produces a readable Vietnamese message instead of a 500 — but a
/// check in the application layer is never atomic, so the constraint has to
/// be there too, and losing the race has to be handled.</para>
///
/// <para><b>Why not just catch EF Core's <c>DbUpdateException</c>?</b>
/// Because a use case lives in <c>Api.Application</c>, which has no
/// reference to EF Core and must not gain one: a layer that catches
/// <c>DbUpdateException</c> has declared that its store is a relational
/// database with Entity Framework in front of it. <c>UnitOfWork</c> catches
/// that type at the boundary and rethrows this one, so the fact stays on
/// the infrastructure side while the handling stays where the error message
/// is written.</para>
///
/// <para>The original is kept as <see cref="Exception.InnerException"/>:
/// nothing is swallowed, and an unexpected constraint still reaches the log
/// with its real cause.</para>
/// </remarks>
public sealed class WriteConflictException(Exception inner)
    : Exception("Cơ sở dữ liệu từ chối lần ghi này.", inner);

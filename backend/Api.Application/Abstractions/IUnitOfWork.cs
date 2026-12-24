namespace Api.Abstractions;

/// <summary>
/// One request's worth of pending writes, and the transaction around them.
/// </summary>
///
/// <remarks>
/// <para><b>Repositories do not save. Only a use case does, through here.</b>
/// That rule is the whole point of this interface, and it is not a matter of
/// taste — five places in this backend depend on the ORDER of their saves:
/// <c>foods</c> has to reach the database before <c>food_nutrition</c>,
/// because the entities carry no navigation between them and the foreign key
/// refuses the other order. If each repository saved its own work, that
/// ordering would move inside repositories where the use case can no longer
/// see it, and the next person to reorder two harmless-looking lines would
/// break it silently.</para>
///
/// <para>So a use case reads exactly as the controller used to:
/// <c>repo.Add(x)</c>, <c>await uow.SaveChangesAsync(ct)</c>,
/// <c>repo.Add(y)</c>, <c>await uow.SaveChangesAsync(ct)</c>,
/// <c>await tx.CommitAsync(ct)</c> — same calls, same order, same meaning.
/// The only thing that changed is that it now talks to an interface.</para>
///
/// <para>The implementation is <c>Api.Data.UnitOfWork</c>, a thin cover over
/// <c>AppDbContext</c> — which, as Microsoft's own documentation says, already
/// IS a Unit of Work. This interface does not re-implement it; it only keeps
/// the name <c>DbContext</c> out of a layer that must not know MySQL
/// exists.</para>
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>
    /// Writes everything pending, in the order it was queued.
    /// </summary>
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>
    /// Opens a transaction. Dispose without committing and it rolls back.
    /// </summary>
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        CancellationToken ct = default);

    /// <summary>
    /// Forgets every pending change and every object read so far.
    ///
    /// <para>Needed after a failed write that is going to be followed by a
    /// query: the rejected row is still queued, and the next save would try
    /// to write it again. Two places do this — both of them after a UNIQUE
    /// constraint turned a create into a <c>409</c>.</para>
    /// </summary>
    void DiscardPendingChanges();

    /// <summary>
    /// Forgets one object, leaving the rest pending.
    ///
    /// <para>The narrower form of <see cref="DiscardPendingChanges"/>, for
    /// registration: when <c>UNIQUE (email)</c> rejects the second of two
    /// simultaneous sign-ups, the row just added has to be dropped before
    /// the lookup that produces the error message, or it would be written
    /// again by the next save in the same request.</para>
    /// </summary>
    void Forget(object entity);

    /// <summary>
    /// Re-reads one object from the database, replacing what is held.
    ///
    /// <para><b>Not optional, and not a cache concern.</b> Two columns of
    /// <c>meal_plans</c> are <c>GENERATED ALWAYS AS … VIRTUAL</c> — MySQL
    /// computes <c>calorie_deviation_pct</c> from the figures just written,
    /// and no C# code can produce it. Reading it means writing first and
    /// then asking the database what it made. Four places do this.</para>
    /// </summary>
    Task ReloadAsync(object entity, CancellationToken ct = default);
}

/// <summary>
/// A database transaction, for the use case that opened it.
/// </summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken ct = default);
    Task RollbackAsync(CancellationToken ct = default);
}

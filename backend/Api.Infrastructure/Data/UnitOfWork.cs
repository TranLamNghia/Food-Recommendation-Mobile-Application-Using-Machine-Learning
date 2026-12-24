using Api.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Api.Data;

/// <summary>
/// <see cref="IUnitOfWork"/> over <see cref="AppDbContext"/>.
/// </summary>
///
/// <remarks>
/// <para>Every method here is one line, and that is the honest shape of it:
/// <c>DbContext</c> is already a Unit of Work, so this class adds no
/// behaviour. What it adds is a NAME that <c>Api.Application</c> is allowed
/// to say. The application layer gets to express "save now", "open a
/// transaction", "re-read this row" without a reference to EF Core, and the
/// knowledge that those words mean EF Core stays on this side of the
/// boundary.</para>
///
/// <para>Scoped, like the context it wraps: one per request, so a use case
/// and the repositories it calls queue their writes into the same place.
/// Registering it any other way would give them separate change trackers
/// and the ordering this type exists to protect would be gone.</para>
/// </remarks>
public sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    /// <summary>
    /// Writes everything pending.
    ///
    /// <para>A refusal by the database arrives as EF Core's
    /// <c>DbUpdateException</c>, which <c>Api.Application</c> cannot name.
    /// It is translated here, at the boundary, into
    /// <see cref="WriteConflictException"/> — the inner exception is kept,
    /// so nothing is lost and an unexpected constraint still reaches the log
    /// with its real cause.</para>
    /// </summary>
    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exc)
        {
            throw new WriteConflictException(exc);
        }
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(
        CancellationToken ct = default)
        => new Transaction(await db.Database.BeginTransactionAsync(ct));

    public void DiscardPendingChanges() => db.ChangeTracker.Clear();

    public void Forget(object entity)
        => db.Entry(entity).State = EntityState.Detached;

    public Task ReloadAsync(object entity, CancellationToken ct = default)
        => db.Entry(entity).ReloadAsync(ct);

    private sealed class Transaction(IDbContextTransaction tx)
        : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken ct = default)
            => tx.CommitAsync(ct);

        public Task RollbackAsync(CancellationToken ct = default)
            => tx.RollbackAsync(ct);

        public ValueTask DisposeAsync() => tx.DisposeAsync();
    }
}

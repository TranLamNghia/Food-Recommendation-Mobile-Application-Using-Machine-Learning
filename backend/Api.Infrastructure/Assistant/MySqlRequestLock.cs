using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Assistant;

/// <summary>
/// <see cref="IRequestLock"/> as a MySQL named lock, so it holds across
/// Cloud Run instances and needs no table.
/// </summary>
///
/// <remarks>
/// A named lock belongs to a CONNECTION. EF Core opens and closes one per
/// query unless told otherwise, so this holds the request's own connection
/// open for as long as the lock is held. If the process dies the connection
/// goes with it and MySQL lets the lock go.
/// </remarks>
public sealed class MySqlRequestLock(AppDbContext db) : IRequestLock
{
    /// <summary>
    /// Longer than the work it guards, whose slow part is the ML service's
    /// five-second budget — so a double tap waits and gets the result.
    /// </summary>
    private const int WaitSeconds = 8;

    public async Task<IAsyncDisposable?> TryAcquireAsync(
        string key, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var got = await db.Database
                .SqlQuery<long?>($"SELECT GET_LOCK({key}, {WaitSeconds}) AS Value")
                .ToListAsync(ct);
            if (got.Single() == 1)
            {
                return new Held(db, key);
            }
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }
        await db.Database.CloseConnectionAsync();
        return null;
    }

    private sealed class Held(AppDbContext db, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            // No token: a client that hung up must still release this, or
            // the pooled connection would carry the lock to someone else.
            try
            {
                await db.Database
                    .SqlQuery<long?>($"SELECT RELEASE_LOCK({key}) AS Value")
                    .ToListAsync();
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }
}

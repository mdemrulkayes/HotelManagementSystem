using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Shared;

/// <summary>What <see cref="RoomLock"/> hands to its work: the context inside the transaction and the clock read after the lock.</summary>
public readonly record struct LockedRoom(CoreDbContext Db, DateTime NowUtc);

/// <summary>
/// Serialises every change that depends on one room's bookings: checkout, confirmation, expiry and moving the room to
/// another hotel (architecture 6.2). It is the only code in <c>Business</c> that begins a transaction.
/// </summary>
public sealed class RoomLock(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    /// <summary>
    /// Takes an update lock on the room row in a new transaction, reads the clock, runs <paramref name="work"/> and
    /// commits. A missing room is <c>not_found</c>. On a concurrency conflict the whole unit runs again with a new
    /// context, up to <paramref name="attempts"/> times; a person's own action passes 1 and reports the conflict itself.
    /// No network call may happen inside <paramref name="work"/>.
    /// </summary>
    public async Task<T> RunAsync<T>(int roomId, Func<LockedRoom, CancellationToken, Task<T>> work, CancellationToken ct,
        int attempts = 3)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            try
            {
                // Held until the end of the transaction, so a second caller waits here and then sees the first one's rows.
                var found = await db.Database
                    .SqlQuery<int>($"SELECT Id AS [Value] FROM HotelRooms WITH (UPDLOCK, ROWLOCK) WHERE Id = {roomId}")
                    .ToListAsync(ct);
                if (found.Count == 0)
                    throw new AppException(Common.Contracts.Shared.ErrorCodes.NotFound, "Room not found.");

                // Only after the lock is granted: a lapsed hold must be judged at the moment the room is ours.
                var result = await work(new LockedRoom(db, time.GetUtcNow().UtcDateTime), ct);
                await transaction.CommitAsync(ct);
                return result;
            }
            catch (DbUpdateConcurrencyException) when (attempt < attempts)
            {
                // The transaction is rolled back when it is disposed; the next attempt starts clean.
            }
        }
    }
}

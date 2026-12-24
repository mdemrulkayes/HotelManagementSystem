using Business.Shared;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace HotelManagementSystem.UnitTests.Business;

public sealed class RoomLockTests : IAsyncLifetime
{
    private SqlDatabase? _database;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SqlDatabase Database => _database!;

    public async ValueTask InitializeAsync() => _database = await SqlDatabase.CreateAsync();

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
            await _database.DisposeAsync();
    }

    private RoomLock Lock(TimeProvider? time = null) => new(Database.Factory(), time ?? TimeProvider.System);

    private async Task<int> RoomAsync(string name = "Room 1") =>
        (await CatalogData.RoomAsync(Database, await CatalogData.HotelAsync(Database, name + " hotel"),
            await CatalogData.TypeAsync(Database, name + " type"), name)).Id;

    [Fact]
    public async Task A_second_caller_for_the_same_room_waits_until_the_first_has_committed()
    {
        var roomId = await RoomAsync();
        var locks = Lock();
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var events = new List<string>();

        var first = locks.RunAsync(roomId, async (_, _) =>
        {
            events.Add("first in");
            entered.SetResult();
            await release.Task;
            events.Add("first out");
            return 1;
        }, Token);
        await entered.Task;
        var second = locks.RunAsync(roomId, (_, _) =>
        {
            events.Add("second in");
            return Task.FromResult(2);
        }, Token);

        await Task.Delay(500, Token);
        Assert.Equal(["first in"], events);
        Assert.False(second.IsCompleted);

        release.SetResult();
        Assert.Equal(1, await first);
        Assert.Equal(2, await second);
        Assert.Equal(["first in", "first out", "second in"], events);
    }

    [Fact]
    public async Task Another_room_does_not_wait()
    {
        var one = await RoomAsync("Room 1");
        var two = await RoomAsync("Room 2");
        var locks = Lock();
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();

        var first = locks.RunAsync(one, async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            return 1;
        }, Token);
        await entered.Task;

        var other = await locks.RunAsync(two, (_, _) => Task.FromResult(2), Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal(2, other);
        release.SetResult();
        await first;
    }

    [Fact]
    public async Task A_room_that_does_not_exist_is_not_found()
    {
        var failure = await Assert.ThrowsAsync<AppException>(
            () => Lock().RunAsync(12345, (_, _) => Task.FromResult(1), Token));

        Assert.Equal(ErrorCodes.NotFound, failure.Code);
    }

    [Fact]
    public async Task The_clock_is_read_after_the_lock_is_granted()
    {
        var roomId = await RoomAsync();
        var start = new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
        var time = new ControlledTime(start);
        var locks = Lock(time);
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource();

        var first = locks.RunAsync(roomId, async (_, _) =>
        {
            entered.SetResult();
            await release.Task;
            return 1;
        }, Token);
        await entered.Task;
        var second = locks.RunAsync(roomId, (locked, _) => Task.FromResult(locked.NowUtc), Token);

        // The second caller is already waiting for the lock when the time passes.
        await Task.Delay(300, Token);
        time.Set(start.AddHours(2));
        release.SetResult();
        await first;

        Assert.Equal(start.AddHours(2).UtcDateTime, await second);
    }

    [Fact]
    public async Task A_concurrency_conflict_runs_the_unit_again_up_to_three_times()
    {
        var roomId = await RoomAsync();
        var runs = 0;

        var result = await Lock().RunAsync(roomId, (_, _) =>
        {
            if (++runs < 3)
                throw new DbUpdateConcurrencyException("lost");
            return Task.FromResult(runs);
        }, Token);

        Assert.Equal(3, result);
    }

    [Fact]
    public async Task A_person_who_asks_for_one_attempt_gets_the_conflict()
    {
        var roomId = await RoomAsync();
        var runs = 0;

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => Lock().RunAsync<int>(roomId, (_, _) =>
        {
            runs++;
            throw new DbUpdateConcurrencyException("lost");
        }, Token, attempts: 1));

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Work_that_fails_leaves_nothing_behind()
    {
        var roomId = await RoomAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Lock().RunAsync<int>(roomId, async (locked, ct) =>
        {
            locked.Db.Amenities.Add(new Amenity { Name = "X", NormalizedName = "X" });
            await locked.Db.SaveChangesAsync(ct);
            throw new InvalidOperationException("boom");
        }, Token));

        await using var db = Database.Context();
        Assert.Empty(await db.Amenities.ToListAsync(Token));
    }

    [Fact]
    public async Task Work_that_succeeds_is_committed_as_one_unit()
    {
        var roomId = await RoomAsync();

        await Lock().RunAsync(roomId, async (locked, ct) =>
        {
            locked.Db.Amenities.Add(new Amenity { Name = "A", NormalizedName = "A" });
            await locked.Db.SaveChangesAsync(ct);
            locked.Db.Amenities.Add(new Amenity { Name = "B", NormalizedName = "B" });
            await locked.Db.SaveChangesAsync(ct);
            return 0;
        }, Token);

        await using var db = Database.Context();
        Assert.Equal(2, await db.Amenities.CountAsync(Token));
    }
}

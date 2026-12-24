// Deliberately wrong and right code, read only by FeatureDependencyTests. One file, so it is easy to see as a whole.

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Payments
{
    internal sealed record PaymentState;

    internal interface IPaymentGateway
    {
        Task<PaymentState> GetAsync();
    }

    internal sealed class ProcessSession;
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Accounts
{
    internal sealed class InAsyncBody
    {
        public async Task RunAsync()
        {
            await Task.Yield();
            _ = new Payments.ProcessSession().ToString();
        }
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Reviews
{
    internal sealed class InLambda
    {
        public Func<object> Make() => () => new Payments.ProcessSession();
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Catalog
{
    internal sealed class InTypeArgument
    {
        public int Count(object items) => ((List<Payments.ProcessSession>)items).Count;
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Bookings
{
    internal sealed class Allowed(Payments.IPaymentGateway gateway)
    {
        public async Task<bool> RunAsync()
        {
            Payments.PaymentState state = await gateway.GetAsync();
            return state is not null;
        }
    }

    internal sealed class PastTheDoor
    {
        public Payments.ProcessSession? Session { get; set; }
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Shared
{
    internal sealed class FromShared
    {
        public Bookings.PastTheDoor? Door { get; set; }
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Shared
{
    /// <summary>The one class that may begin a transaction.</summary>
    internal sealed class RoomLock(Microsoft.EntityFrameworkCore.DbContext db)
    {
        public async Task RunAsync() => await (await db.Database.BeginTransactionAsync()).CommitAsync();
    }
}

namespace HotelManagementSystem.UnitTests.Architecture.Sample.Rooms
{
    internal sealed class BeginsInAsyncBody(Microsoft.EntityFrameworkCore.DbContext db)
    {
        public async Task RunAsync()
        {
            await Task.Yield();
            await using var transaction = await db.Database.BeginTransactionAsync();
        }
    }

    internal sealed class BeginsInLambda(Microsoft.EntityFrameworkCore.DbContext db)
    {
        public Func<object> Make() => () => db.Database.BeginTransaction();
    }

    internal sealed class SavesWithoutTransaction(Microsoft.EntityFrameworkCore.DbContext db)
    {
        public Task<int> RunAsync() => db.SaveChangesAsync();
    }
}

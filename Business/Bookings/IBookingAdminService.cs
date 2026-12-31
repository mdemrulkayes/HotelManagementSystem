using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Shared;

namespace Business.Bookings;

public interface IBookingAdminService          // Admin
{
    Task<PagedResult<BookingRow>> ListAsync(Actor a, BookingListQuery q, CancellationToken ct);
    Task<BookingDetail> GetAsync(Actor a, int id, CancellationToken ct);
    Task<BookingDetail> CheckInAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> CheckOutAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> CancelAsync(Actor a, int id, string version, CancellationToken ct);
    Task<BookingDetail> RetryRefundAsync(Actor a, int id, string version, CancellationToken ct);
}

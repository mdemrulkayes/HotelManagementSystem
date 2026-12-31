using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Shared;

namespace Business.Reviews;

public interface IReviewAdminService           // Admin
{
    /// <summary>25 a page, newest first. <paramref name="hidden"/> null lists both.</summary>
    Task<PagedResult<ReviewRow>> ListAsync(Actor a, int? hotelId, bool? hidden, int page, CancellationToken ct);

    /// <summary>Hides or restores. Doing it twice is not an error. Not found for an unknown id.</summary>
    Task SetHiddenAsync(Actor a, int id, bool hidden, CancellationToken ct);
}

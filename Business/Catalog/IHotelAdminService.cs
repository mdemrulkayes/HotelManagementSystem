using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Catalog;

namespace Business.Catalog;

public interface IHotelAdminService            // Admin; ListOptions also Developer
{
    Task<IReadOnlyList<LookupItem>> ListOptionsAsync(Actor a, CancellationToken ct);
    Task<IReadOnlyList<HotelRow>> ListAsync(Actor a, CancellationToken ct);
    Task<HotelRow> GetAsync(Actor a, int id, CancellationToken ct);
    Task<HotelRow> SaveAsync(Actor a, int? id, HotelInput input, string? version, CancellationToken ct);
    IReadOnlyList<TimeZoneOption> TimeZones();
}

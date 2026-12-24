using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Catalog;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Catalog;

/// <summary>E4: what the search form offers, for anyone.</summary>
public sealed class GetSearchOptions(IDbContextFactory<CoreDbContext> contexts, HotelClock clock)
{
    public async Task<SearchOptions> HandleAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        var hotels = await db.Hotels.AsNoTracking().Where(h => h.IsActive)
            .OrderBy(h => h.Name).ThenBy(h => h.Id)
            .Select(h => new { h.Id, h.Name, h.TimeZoneId }).ToListAsync(ct);
        var types = await db.RoomTypes.AsNoTracking().OrderBy(t => t.Name).ThenBy(t => t.Id)
            .Select(t => new LookupItem(t.Id, t.Name)).ToListAsync(ct);
        var amenities = await db.Amenities.AsNoTracking().OrderBy(a => a.Name).ThenBy(a => a.Id)
            .Select(a => new LookupItem(a.Id, a.Name)).ToListAsync(ct);

        return new SearchOptions(
            hotels.Select(h => new HotelOption(h.Id, h.Name, clock.Today(h.TimeZoneId))).ToList(), types, amenities);
    }
}

using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Shared;

namespace Business.Rooms;

public interface IRoomAdminService             // Admin, Developer
{
    Task<PagedResult<RoomRow>> ListAsync(Actor a, RoomListQuery q, CancellationToken ct);
    Task<RoomEdit> GetAsync(Actor a, int id, CancellationToken ct);
    Task<int> SaveAsync(Actor a, int? id, RoomInput input, string? version, CancellationToken ct);
    Task SetActiveAsync(Actor a, int id, bool active, string version, CancellationToken ct);
    Task DeleteAsync(Actor a, int id, string version, CancellationToken ct);
}

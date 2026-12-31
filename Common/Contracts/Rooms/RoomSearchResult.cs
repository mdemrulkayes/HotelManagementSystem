using Common.Contracts.Shared;

namespace Common.Contracts.Rooms;

/// <summary>
/// 50 a page. <see cref="AnyRoomsExist"/> is false when no room could be offered at all, whatever the filters, so the
/// page can tell "nothing here yet" from "nothing matches".
/// </summary>
public sealed record RoomSearchResult(PagedResult<RoomSummary> Rooms, bool AnyRoomsExist);

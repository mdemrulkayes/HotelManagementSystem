using Common.Contracts.Catalog;
using Common.Contracts.Rooms;

namespace HotelManagementSystem.BlazorWasm.Core;

/// <summary>The catalogue endpoints E4 to E6. Prices in the answers come from the API and are shown as they are.</summary>
public interface ICatalogService
{
    Task<SearchOptions> GetSearchOptions();
    Task<RoomSearchResult> SearchRooms(RoomSearch search);
    /// <summary>Null means the session had ended; the shell then says so.</summary>
    Task<RoomDetails?> GetRoom(int roomId);
    /// <summary>E7: the price of a stay from the server. Null means the session had ended.</summary>
    Task<Quote?> GetQuote(int roomId, StayQuery stay);
}

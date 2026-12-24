using System.Globalization;
using Common.Contracts.Catalog;
using Common.Contracts.Rooms;
using HotelManagementSystem.BlazorWasm.Auth;
using HotelManagementSystem.BlazorWasm.Core;

namespace HotelManagementSystem.BlazorWasm.Service;

public class CatalogService(ApiClient api, SessionMonitor session) : ICatalogService
{
    public Task<SearchOptions> GetSearchOptions() => api.GetAsync<SearchOptions>("search-options");

    public Task<RoomSearchResult> SearchRooms(RoomSearch search) => api.GetAsync<RoomSearchResult>("rooms" + Query(search));

    public Task<RoomDetails?> GetRoom(int roomId) => session.RunAsync(() => api.GetAsync<RoomDetails>($"rooms/{roomId}"));

    public static string Query(RoomSearch search)
    {
        var parts = new List<string>();
        void Add(string name, object? value)
        {
            if (value is null) return;
            var text = value switch
            {
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
            parts.Add($"{name}={Uri.EscapeDataString(text!)}");
        }

        Add("checkIn", search.CheckIn);
        Add("checkOut", search.CheckOut);
        Add("guests", search.Guests);
        Add("hotelId", search.HotelId);
        Add("typeId", search.TypeId);
        foreach (var id in search.AmenityIds ?? []) Add("amenityIds", id);
        Add("maxRate", search.MaxRate);
        if (search.Page != 1) Add("page", search.Page);
        return parts.Count == 0 ? "" : "?" + string.Join('&', parts);
    }
}

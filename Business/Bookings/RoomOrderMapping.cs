using Common.Contracts.Bookings;
using DataAccess.Data;

namespace Business.Bookings;

public static class RoomOrderMapping
{
    /// <summary>A new order. The id comes from the database and a new order is never already paid.</summary>
    public static RoomOrderDetails ToNewOrder(this RoomOrderDTO order) => new()
    {
        UserId = order.UserId,
        StripeSessionId = order.StripeSessionId,
        CheckInDate = order.CheckInDate,
        CheckOutDate = order.CheckOutDate,
        TotalCost = order.TotalCost,
        RoomId = order.RoomId,
        Name = order.Name,
        Email = order.Email,
    };

    public static RoomOrderDTO ToDto(this RoomOrderDetails order) => new()
    {
        Id = order.Id,
        UserId = order.UserId ?? "",
        StripeSessionId = order.StripeSessionId ?? "",
        CheckInDate = order.CheckInDate,
        CheckOutDate = order.CheckOutDate,
        TotalCost = order.TotalCost,
        RoomId = order.RoomId,
        IsPaymentSuccessful = order.IsPaymentSuccessful,
        Name = order.Name ?? "",
        Email = order.Email ?? "",
    };
}

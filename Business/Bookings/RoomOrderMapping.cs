using System;
using Common.Contracts.Bookings;
using DataAccess.Data;
using BookingStatus = DataAccess.Data.BookingStatus;

namespace Business.Bookings;

public static class RoomOrderMapping
{
    /// <summary>
    /// A new order, kept as a Pending booking until payment is verified. The id comes from the database and a new
    /// order is never already paid. Temporary: slice 4 replaces the old checkout.
    /// </summary>
    public static Booking ToNewOrder(this RoomOrderDTO order) => new()
    {
        UserId = order.UserId,
        StripeSessionId = order.StripeSessionId,
        CheckIn = DateOnly.FromDateTime(order.CheckInDate),
        CheckOut = DateOnly.FromDateTime(order.CheckOutDate),
        Total = order.TotalCost,
        Subtotal = order.TotalCost,
        CancellationWindowDays = 2,
        Status = BookingStatus.Pending,
        CreatedUtc = DateTime.UtcNow,
        RoomId = order.RoomId,
        GuestName = order.Name,
        GuestEmail = order.Email,
    };

    public static RoomOrderDTO ToDto(this Booking order) => new()
    {
        Id = order.Id,
        UserId = order.UserId ?? "",
        StripeSessionId = order.StripeSessionId ?? "",
        CheckInDate = order.CheckIn.ToDateTime(TimeOnly.MinValue),
        CheckOutDate = order.CheckOut.ToDateTime(TimeOnly.MinValue),
        TotalCost = (long)order.Total,
        RoomId = order.RoomId,
        IsPaymentSuccessful = order.PaymentReceivedUtc is not null || order.LegacyIsPaid == true,
        Name = order.GuestName,
        Email = order.GuestEmail ?? "",
    };
}

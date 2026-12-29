using System;
using System.Linq;
using Business.Images;
using Business.Shared;
using DataAccess.Data;
using Contract = Common.Contracts.Bookings;

namespace Business.Bookings;

/// <summary>A booking of the guest as the database returns it, and its conversion to <see cref="Contract.MyBooking"/>.</summary>
internal sealed record MyBookingRow(Booking Booking, string RoomName, string HotelName, string TimeZoneId, string? Image, int? ReviewStars);

internal static class MyBookingMapping
{
    public static IQueryable<MyBookingRow> Project(this IQueryable<Booking> bookings, IQueryable<Review> reviews) => bookings.Select(b => new MyBookingRow(
        b, b.Room!.Name, b.Room.Hotel!.Name, b.Room.Hotel.TimeZoneId,
        b.Room.HotelRoomImages.Where(i => i.FileName != null).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => i.FileName).FirstOrDefault(),
        reviews.Where(r => r.BookingId == b.Id).Select(r => (int?)r.Stars).FirstOrDefault()));

    public static Contract.MyBooking ToMyBooking(this MyBookingRow row, DateTime nowUtc, IImageStore images)
    {
        var b = row.Booking;
        var today = HotelClock.Today(row.TimeZoneId, new DateTimeOffset(nowUtc, TimeSpan.Zero));
        var cancel = BookingRules.CanCancel(b, today, CancelRule.Owner);
        var reviewBlocked = ReviewRules.BlockedReason(b.Status, row.ReviewStars is not null);
        var live = BookingRules.IsHoldLive(b, nowUtc);
        return new Contract.MyBooking(b.Id, BookingRules.Reference(b.Id), b.RoomId, row.RoomName, row.HotelName,
            row.Image is null ? null : images.UrlFor(row.Image), b.CheckIn, b.CheckOut, b.Guests,
            BookingRules.Nights(b.CheckIn, b.CheckOut), b.NightlyRate, b.Subtotal, b.TaxPercent, b.Tax, b.Total,
            BookingRules.Currency, BookingRules.ShownStatus(b, nowUtc), b.RefundState.ToContract(),
            b.PaymentReceivedUtc is not null,
            live ? DateTime.SpecifyKind(b.HoldExpiresUtc!.Value, DateTimeKind.Utc) : null,
            cancel.Allowed, BookingRules.CancelByDate(b.CheckIn, b.CancellationWindowDays), cancel.BlockedReason,
            reviewBlocked is null, reviewBlocked, row.ReviewStars,
            b.CreatedUtc is { } created ? DateTime.SpecifyKind(created, DateTimeKind.Utc) : null);
    }
}

using System;
using System.Collections.Generic;
using Business.Shared;

namespace Business.Bookings;

/// <summary>
/// A booking for the admin. <paramref name="PaymentReference"/> is non-null exactly when the booking counts as paid
/// (so a cancel returns money), and then names the payment or says that a migrated booking has no reference.
/// </summary>
public sealed record BookingDetail(BookingRow Booking, string? GuestEmail, string? GuestPhone, int? Guests,
    decimal? NightlyRate, decimal TaxPercent, int CancellationWindowDays, DateOnly HotelToday,
    string? RefundFailureReason, string? PaymentReference, string? RefundReference,
    EmailOutcome ConfirmationEmail, EmailOutcome CancellationEmail, IReadOnlyList<BookingEvent> History,
    ActionState CheckIn, ActionState CheckOut, ActionState Cancel, ActionState RetryRefund, string Version);

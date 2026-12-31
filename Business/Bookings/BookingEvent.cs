using System;
using Common.Contracts.Bookings;

namespace Business.Bookings;

/// <summary>One row of a booking's history. A null status or refund state did not change in that event.</summary>
public sealed record BookingEvent(BookingStatus? Status, RefundState? RefundState, DateTime At, string Actor);

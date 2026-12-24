using System;
using System.Collections.Generic;

namespace Common.Contracts.Dashboard;

/// <summary>
/// <see cref="From"/> and <see cref="To"/> are inclusive. <see cref="EmailEnabled"/> is true when mail settings exist;
/// <see cref="EmailFailedCount"/> counts bookings whose email failed.
/// </summary>
public sealed record DashboardData(DateOnly From, DateOnly To, DashboardFigures Total,
    IReadOnlyList<HotelFigures> ByHotel, bool EmailEnabled, int EmailFailedCount);

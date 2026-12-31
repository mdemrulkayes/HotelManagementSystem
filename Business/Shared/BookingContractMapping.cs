using System;
using Stored = DataAccess.Data;
using Contract = Common.Contracts.Bookings;

namespace Business.Shared;

/// <summary>Stored enums to the contract enums of the API, which have the same members except <c>Unmapped</c>.</summary>
public static class BookingContractMapping
{
    /// <summary>
    /// <c>Unmapped</c> exists only between the Bookings migration and the upgrade step, and the apps do not start in
    /// between; it is shown as Expired, the one status that grants and blocks nothing.
    /// </summary>
    public static Contract.BookingStatus ToContract(this Stored.BookingStatus status) => status switch
    {
        Stored.BookingStatus.Pending => Contract.BookingStatus.Pending,
        Stored.BookingStatus.Confirmed => Contract.BookingStatus.Confirmed,
        Stored.BookingStatus.CheckedIn => Contract.BookingStatus.CheckedIn,
        Stored.BookingStatus.CheckedOut => Contract.BookingStatus.CheckedOut,
        Stored.BookingStatus.Cancelled => Contract.BookingStatus.Cancelled,
        Stored.BookingStatus.Expired or Stored.BookingStatus.Unmapped => Contract.BookingStatus.Expired,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static Contract.RefundState ToContract(this Stored.RefundState state) => state switch
    {
        Stored.RefundState.None => Contract.RefundState.None,
        Stored.RefundState.Pending => Contract.RefundState.Pending,
        Stored.RefundState.Refunded => Contract.RefundState.Refunded,
        Stored.RefundState.Failed => Contract.RefundState.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(state)),
    };
}

using System;

namespace DataAccess.Data;

/// <summary>One change of a booking's status or refund state, written in the same save as the change.</summary>
public class BookingStatusChange
{
    public const int ActorNameMaxLength = 256;
    public const int ActorUserIdMaxLength = 450;

    /// <summary>The actor name of workers and of the upgrade.</summary>
    public const string SystemActor = "System";

    public long Id { get; set; }
    public int BookingId { get; set; }
    public BookingStatus? Status { get; set; }
    public RefundState? RefundState { get; set; }
    public DateTime AtUtc { get; set; }
    public string? ActorUserId { get; set; }
    public string ActorName { get; set; } = SystemActor;

    public virtual Booking? Booking { get; set; }
}

using System;
using System.ComponentModel.DataAnnotations;

namespace Common.Contracts.Bookings;

/// <summary>A room order as the guest site sends and receives it.</summary>
public class RoomOrderDTO
{
    public int Id { get; set; }

    /// <summary>Set by the server from the token; a value sent by a caller is ignored.</summary>
    public string UserId { get; set; } = "";

    [Required]
    public string StripeSessionId { get; set; } = "";

    public DateTime CheckInDate { get; set; }
    public DateTime CheckOutDate { get; set; }
    public long TotalCost { get; set; }
    public int RoomId { get; set; }
    public bool IsPaymentSuccessful { get; set; }

    [Required]
    public string Name { get; set; } = "";

    [Required]
    public string Email { get; set; } = "";
}

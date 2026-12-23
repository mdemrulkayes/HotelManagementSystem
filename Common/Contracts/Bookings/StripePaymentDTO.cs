using System.ComponentModel.DataAnnotations;

namespace Common.Contracts.Bookings;

public class StripePaymentDTO
{
    [Required]
    public string ProductName { get; set; } = "";

    /// <summary>Whole US dollars.</summary>
    [Range(1, 999_999)]
    public long Amount { get; set; }

    public string? ImageUrl { get; set; }
}

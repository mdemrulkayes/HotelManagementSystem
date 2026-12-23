using System.ComponentModel.DataAnnotations;

namespace Common.Contracts.Accounts;

public class ConfirmEmailDTO
{
    [Required]
    public string Code { get; set; } = "";

    [Required]
    public string UserId { get; set; } = "";
}

using System.ComponentModel.DataAnnotations;

namespace Common.Contracts.Accounts;

public class FacebookAuthenticationDto
{
    public string? FbId { get; set; }
    public string? Name { get; set; }

    [Required]
    public string Email { get; set; } = "";
}

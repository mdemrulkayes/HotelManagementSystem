using System.ComponentModel.DataAnnotations;

namespace Common.Contracts.Accounts;

public class RefreshTokenModel
{
    [Required(ErrorMessage = "Expired token is required")]
    public string ExpiredToken { get; set; } = "";

    [Required(ErrorMessage = "Refresh token is required")]
    public string RefreshToken { get; set; } = "";
}

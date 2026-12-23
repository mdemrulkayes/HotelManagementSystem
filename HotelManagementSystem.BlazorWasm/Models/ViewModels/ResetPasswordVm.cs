using System.ComponentModel.DataAnnotations;

namespace HotelManagementSystem.BlazorWasm.Models.ViewModels;

public class ResetPasswordVm
{
    [Required(ErrorMessage = "New password is required.")]
    public string NewPassword { get; set; } = "";

    [Required(ErrorMessage = "Confirm the new password.")]
    [Compare(nameof(NewPassword), ErrorMessage = "The two passwords must match.")]
    public string ConfirmNewPassword { get; set; } = "";
}

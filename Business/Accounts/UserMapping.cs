using Common.Contracts.Accounts;
using DataAccess.Data;

namespace Business.Accounts;

public static class UserMapping
{
    /// <summary>Token and role are not stored on the user and are left empty.</summary>
    public static UserDTO ToDto(this ApplicationUser user) => new()
    {
        Id = user.Id,
        Name = user.Name ?? "",
        Email = user.Email ?? "",
        PhoneNo = user.PhoneNumber,
        RefreshToken = user.RefreshToken,
        UserType = user.UserType,
    };

    public static ApplicationUser ToNewUser(this UserRequestDTO request) => new()
    {
        Name = request.Name,
        Email = request.Email,
        UserName = request.Email,
        PhoneNumber = request.PhoneNo,
    };

    /// <summary>Id, email and user name never change through an update.</summary>
    public static void ApplyTo(this UserDTO source, ApplicationUser user)
    {
        user.Name = source.Name;
        user.PhoneNumber = source.PhoneNo;
        user.RefreshToken = source.RefreshToken;
        user.UserType = source.UserType;
    }
}

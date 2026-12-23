using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Shared;

namespace Business.Bookings;

internal static class OrderAccess
{
    public static void Require(Actor actor)
    {
        if (!actor.Roles.Contains(AppRoles.User) && !actor.Roles.Contains(AppRoles.Developer))
            throw new AppException(ErrorCodes.Forbidden, "Your role cannot book rooms.");
    }
}

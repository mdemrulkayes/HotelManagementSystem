using System.Linq;
using Common.Contracts.Shared;

namespace Business.Shared;

public static class ActorExtensions
{
    /// <summary>Refuses the call unless the actor has one of the roles. Pages hide actions, but this is the barrier.</summary>
    public static void RequireRole(this Actor actor, params string[] roles)
    {
        if (!roles.Any(actor.Roles.Contains))
            throw new AppException(ErrorCodes.Forbidden, "You do not have access to this.");
    }
}

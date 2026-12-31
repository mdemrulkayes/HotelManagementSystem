using DataAccess.Data;

namespace Business.Shared;

/// <summary>Who made a change of a booking, for its <c>BookingStatusChanges</c> row.</summary>
public sealed record ChangedBy(string? UserId, string Name)
{
    /// <summary>Workers, webhooks and the upgrade.</summary>
    public static ChangedBy System { get; } = new(null, BookingStatusChange.SystemActor);

    public static ChangedBy Person(Actor actor) => new(actor.UserId, actor.Name);
}

namespace Common.Contracts.Dashboard;

/// <summary>The four figures of a period for some hotels (architecture 6.9). Money is in the hotels' currency.</summary>
public sealed record DashboardFigures(decimal OccupancyPercent, int BookedRoomNights, int AvailableRoomNights,
    decimal Revenue, decimal Tax);

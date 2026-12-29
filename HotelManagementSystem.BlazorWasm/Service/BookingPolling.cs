namespace HotelManagementSystem.BlazorWasm.Service;

/// <summary>How the booking page re-checks a payment that has not arrived yet (ux.md G4: every 3 s for 30 s).</summary>
public sealed record BookingPolling(TimeSpan Interval, TimeSpan Window)
{
    public static BookingPolling Default { get; } = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30));

    /// <summary>How many checks fit in the window, the first one included.</summary>
    public int Attempts => Interval <= TimeSpan.Zero ? 1 : (int)(Window.Ticks / Interval.Ticks) + 1;
}

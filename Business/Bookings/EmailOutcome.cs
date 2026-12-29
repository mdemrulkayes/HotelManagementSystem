namespace Business.Bookings;

/// <summary>How a booking's message went (architecture 5.5). <see cref="NotDue"/>: no message was queued for it.</summary>
public enum EmailOutcome { NotDue, Pending, Sent, Failed, Off }

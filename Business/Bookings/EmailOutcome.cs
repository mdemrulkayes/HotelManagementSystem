namespace Business.Bookings;

/// <summary>How a booking's message went (architecture 5.5). Until the email table exists every booking reports <see cref="NotDue"/>.</summary>
public enum EmailOutcome { NotDue, Pending, Sent, Failed, Off }

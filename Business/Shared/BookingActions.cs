namespace Business.Shared;

/// <summary>What may be done to a booking now, with reasons (architecture 5.5).</summary>
public sealed record BookingActions(ActionState CheckIn, ActionState CheckOut, ActionState Cancel, ActionState RetryRefund);

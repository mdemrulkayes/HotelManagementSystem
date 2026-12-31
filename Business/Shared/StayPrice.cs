namespace Business.Shared;

/// <summary>The money of a stay. <see cref="Total"/> is <see cref="Subtotal"/> plus <see cref="Tax"/>.</summary>
public readonly record struct StayPrice(decimal NightlyRate, int Nights, decimal Subtotal, decimal TaxPercent,
    decimal Tax, decimal Total);

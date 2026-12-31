namespace Business.Payments;

/// <summary>The provider's own status of a session.</summary>
public enum SessionState
{
    /// <summary>Can still be paid.</summary>
    Open,

    /// <summary>The customer finished paying (see <see cref="PaymentSession.Paid"/>; asynchronous methods may still be unpaid).</summary>
    Complete,

    /// <summary>Can no longer be paid. Money cannot arrive for it any more.</summary>
    Expired,
}

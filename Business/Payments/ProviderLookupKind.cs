namespace Business.Payments;

/// <summary>How reading something from the payment provider ended.</summary>
public enum ProviderLookupKind
{
    /// <summary>The answer is in the result.</summary>
    Found,

    /// <summary>The provider has no such thing.</summary>
    NotFound,

    /// <summary>Unreachable, timed out, not configured, or an answer too large to be complete: nothing is known.</summary>
    Unavailable,
}

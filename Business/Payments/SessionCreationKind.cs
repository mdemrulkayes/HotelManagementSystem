namespace Business.Payments;

/// <summary>How creating a session ended (architecture 6.3).</summary>
public enum SessionCreationKind
{
    /// <summary>A session exists: <see cref="SessionCreation.SessionId"/> and <see cref="SessionCreation.Url"/> are set.</summary>
    Created,

    /// <summary>The provider says another request with the same key is still running. Wait and ask again with the same key.</summary>
    KeyInUse,

    /// <summary>A definite refusal, or the provider is not configured. No session exists for this request.</summary>
    Refused,

    /// <summary>Timeout, connection error or server error after the client's own retries. A session may or may not exist.</summary>
    Unknown,
}

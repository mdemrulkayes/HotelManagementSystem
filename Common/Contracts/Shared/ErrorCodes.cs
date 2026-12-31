namespace Common.Contracts.Shared;

/// <summary>Machine-readable <c>code</c> of an error response.</summary>
public static class ErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string InvalidSignature = "invalid_signature";
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string AccountNotLinked = "account_not_linked";
    public const string NotFound = "not_found";
    public const string RoomUnavailable = "room_unavailable";
    public const string OwnHoldExists = "own_hold_exists";
    public const string StatusChanged = "status_changed";
    public const string NotAllowed = "not_allowed";
    public const string AlreadyReviewed = "already_reviewed";
    public const string PaymentUnavailable = "payment_unavailable";
    public const string ServerError = "server_error";
}

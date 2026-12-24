using DataAccess.Data;

namespace Business.Shared;

/// <summary>Who may review a stay. Used by <c>AddReview</c> and by the booking lists, which show the answer.</summary>
public static class ReviewRules
{
    public const string AfterCheckOut = "You can review a stay after check-out.";
    public const string AlreadyReviewed = "You have already reviewed this stay.";
    public const string NoStay = "This booking was not a stay, so it can't be reviewed.";

    /// <summary>Null when the owner may review now; otherwise the reason, in words for people.</summary>
    public static string? BlockedReason(BookingStatus status, bool reviewed) => status switch
    {
        BookingStatus.CheckedOut => reviewed ? AlreadyReviewed : null,
        BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.CheckedIn => AfterCheckOut,
        _ => NoStay,
    };
}

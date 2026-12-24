using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;
using Common.Contracts.Accounts;
using Common.Contracts.Reviews;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Reviews;

/// <summary>
/// E15: the guest of a Checked-out booking reviews the stay, once. The room, the stay and the first name come from the
/// booking, never from the request. The text is stored as typed; every output encodes it.
/// </summary>
public sealed class AddReview(IDbContextFactory<CoreDbContext> contexts, TimeProvider time)
{
    public async Task<ReviewItem> HandleAsync(Actor actor, int bookingId, ReviewRequest request, CancellationToken ct)
    {
        actor.RequireRole(AppRoles.User, AppRoles.Developer);

        await using var db = await contexts.CreateDbContextAsync(ct);
        // Someone else's booking is not found, whatever the request says.
        var booking = await db.Bookings.AsNoTracking().Where(b => b.Id == bookingId && b.UserId == actor.UserId)
            .Select(b => new { b.Id, b.RoomId, b.Status, b.GuestName }).SingleOrDefaultAsync(ct)
            ?? throw new AppException(ErrorCodes.NotFound, "Booking not found.");

        var reviewed = await db.Reviews.AnyAsync(r => r.BookingId == bookingId, ct);
        if (ReviewRules.BlockedReason(booking.Status, reviewed) is { } reason)
        {
            throw reviewed && booking.Status == DataAccess.Data.BookingStatus.CheckedOut
                ? new AppException(ErrorCodes.AlreadyReviewed, reason)
                : new AppException(ErrorCodes.NotAllowed, reason) { CurrentStatus = booking.Status.ToContract() };
        }

        Validate(request);

        var review = new Review
        {
            BookingId = booking.Id, RoomId = booking.RoomId, Stars = request.Stars, Text = request.Text,
            FirstName = FirstNameOf(booking.GuestName), CreatedUtc = time.GetUtcNow().UtcDateTime,
        };
        db.Reviews.Add(review);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (RowVersions.IsDuplicate(exception))
        {
            // A parallel post took the booking between the check and the save; the unique key decided.
            throw new AppException(ErrorCodes.AlreadyReviewed, ReviewRules.AlreadyReviewed, exception);
        }

        return new ReviewItem(review.Id, review.FirstName, review.Stars, review.Text,
            DateTime.SpecifyKind(review.CreatedUtc, DateTimeKind.Utc));
    }

    private static void Validate(ReviewRequest request)
    {
        var errors = new FieldErrors();
        if (request.Stars is < 1 or > 5)
            errors.Add("stars", "Choose 1 to 5 stars.");
        if (string.IsNullOrWhiteSpace(request.Text))
            errors.Add("text", "Write a few words about your stay.");
        else if (request.Text.Length > Review.TextMaxLength)
            errors.Add("text", $"The review can have at most {Review.TextMaxLength} characters.");
        errors.ThrowIfAny();
    }

    /// <summary>The first word of the name on the booking. Something that looks like an address is not a name.</summary>
    internal static string FirstNameOf(string? guestName)
    {
        var first = (guestName ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is null || first.Contains('@'))
            return "Guest";
        return first.Length > Review.FirstNameMaxLength ? first[..Review.FirstNameMaxLength] : first;
    }
}

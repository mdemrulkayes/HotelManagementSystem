using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("Bookings", table =>
        {
            // The legacy exemptions exist because the old browser supplied dates and amount; such rows are kept and
            // marked for review (architecture 3.1).
            table.HasCheckConstraint("CK_Bookings_Dates", "[CheckOut] > [CheckIn] OR [LegacyIsPaid] IS NOT NULL");
            table.HasCheckConstraint("CK_Bookings_Status", "[Status] BETWEEN 0 AND 6");
            table.HasCheckConstraint("CK_Bookings_RefundState", "[RefundState] BETWEEN 0 AND 3");
            table.HasCheckConstraint("CK_Bookings_Guests", "[Guests] IS NULL OR [Guests] > 0");
            table.HasCheckConstraint("CK_Bookings_TaxPercent", "[TaxPercent] BETWEEN 0 AND 100");
            table.HasCheckConstraint("CK_Bookings_Total", "[Total] = [Subtotal] + [Tax]");
            table.HasCheckConstraint("CK_Bookings_Amounts",
                "([Subtotal] >= 0 AND [Tax] >= 0 AND ([NightlyRate] IS NULL OR [NightlyRate] >= 0)) OR [LegacyIsPaid] IS NOT NULL");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.UserId).HasMaxLength(450);
        // GuestName, GuestEmail, LegacyUserId and CheckoutUrl stay nvarchar(max): legacy values are not truncated.
        builder.Property(x => x.GuestName).IsRequired();
        builder.Property(x => x.NightlyRate).HasPrecision(18, 2);
        builder.Property(x => x.TaxPercent).HasPrecision(5, 2);
        builder.Property(x => x.Subtotal).HasPrecision(18, 2);
        builder.Property(x => x.Tax).HasPrecision(18, 2);
        builder.Property(x => x.Total).HasPrecision(18, 2);
        builder.Property(x => x.Status).HasConversion<byte>();
        builder.Property(x => x.RefundState).HasConversion<byte>();
        builder.Property(x => x.StripeSessionId).HasMaxLength(Booking.SessionIdMaxLength);
        builder.Property(x => x.PaymentIntentId).HasMaxLength(Booking.PaymentIntentIdMaxLength);
        builder.Property(x => x.RefundId).HasMaxLength(Booking.RefundIdMaxLength);
        builder.Property(x => x.RefundFailureReason).HasMaxLength(Booking.RefundFailureReasonMaxLength);
        builder.Property(x => x.ReviewNote).HasMaxLength(Booking.ReviewNoteMaxLength);
        // Never generated: otherwise EF leaves out the default 0 on insert and a later table default would win.
        builder.Property(x => x.RefundAttempt).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.RefundTries).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.RoomId, x.CheckIn, x.CheckOut }).IncludeProperties(x => new { x.Status, x.HoldExpiresUtc });
        builder.HasIndex(x => new { x.UserId, x.Id }).IsDescending(false, true);
        builder.HasIndex(x => new { x.Status, x.HoldExpiresUtc });
        builder.HasIndex(x => x.HoldExpiresUtc).HasFilter("[PaymentSettledUtc] IS NULL");
        builder.HasIndex(x => new { x.RefundState, x.RefundNextTryUtc }).HasFilter("[RefundState] = 1");
        builder.HasIndex(x => x.StripeSessionId);
        builder.HasIndex(x => x.PaymentIntentId).IsUnique().HasFilter("[PaymentIntentId] IS NOT NULL");
        builder.HasIndex(x => x.RefundId).IsUnique().HasFilter("[RefundId] IS NOT NULL");
    }
}

internal sealed class BookingStatusChangeConfiguration : IEntityTypeConfiguration<BookingStatusChange>
{
    public void Configure(EntityTypeBuilder<BookingStatusChange> builder)
    {
        builder.ToTable("BookingStatusChanges");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<byte?>();
        builder.Property(x => x.RefundState).HasConversion<byte?>();
        builder.Property(x => x.ActorUserId).HasMaxLength(BookingStatusChange.ActorUserIdMaxLength);
        builder.Property(x => x.ActorName).IsRequired().HasMaxLength(BookingStatusChange.ActorNameMaxLength);
        builder.HasOne(x => x.Booking).WithMany(x => x.StatusChanges).HasForeignKey(x => x.BookingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.BookingId, x.Id });
    }
}

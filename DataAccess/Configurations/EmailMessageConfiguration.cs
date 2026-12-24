using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

internal sealed class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> builder)
    {
        builder.ToTable("EmailMessages", table =>
        {
            table.HasCheckConstraint("CK_EmailMessages_Kind", "[Kind] BETWEEN 1 AND 2");
            table.HasCheckConstraint("CK_EmailMessages_Status", "[Status] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_EmailMessages_Tries", "[Tries] >= 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<byte>();
        builder.Property(x => x.Status).HasConversion<byte>();
        // Never generated: otherwise EF leaves out 0 on insert and a later table default would win.
        builder.Property(x => x.Tries).HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.LastError).HasMaxLength(EmailMessage.LastErrorMaxLength);
        builder.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
        // Also serves the lookup by booking.
        builder.HasIndex(x => new { x.BookingId, x.Kind }).IsUnique();
        builder.HasIndex(x => new { x.Status, x.NextTryUtc });
    }
}

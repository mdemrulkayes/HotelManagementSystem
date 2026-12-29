using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

internal sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> builder)
    {
        builder.ToTable("Reviews", table =>
        {
            table.HasCheckConstraint("CK_Reviews_Stars", "[Stars] BETWEEN 1 AND 5");
            // LEN ignores trailing spaces, so a text of spaces only is empty.
            table.HasCheckConstraint("CK_Reviews_Text", "LEN([Text]) >= 1");
            table.HasCheckConstraint("CK_Reviews_FirstName", "LEN([FirstName]) >= 1");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).IsRequired().HasMaxLength(Review.TextMaxLength);
        builder.Property(x => x.FirstName).IsRequired().HasMaxLength(Review.FirstNameMaxLength);
        builder.Property(x => x.HiddenByUserId).HasMaxLength(Review.HiddenByUserIdMaxLength);
        // Never generated: otherwise EF leaves out false on insert and a later table default would win.
        builder.Property(x => x.IsHidden).HasDefaultValue(false).ValueGeneratedNever();
        builder.HasOne(x => x.Booking).WithOne().HasForeignKey<Review>(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Room).WithMany().HasForeignKey(x => x.RoomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.HiddenByUserId).OnDelete(DeleteBehavior.Restrict);
        // BookingId is unique through the one-to-one key. The room's visible reviews, newest first.
        builder.HasIndex(x => new { x.RoomId, x.IsHidden, x.CreatedUtc });
        builder.HasIndex(x => x.HiddenByUserId).HasFilter("[HiddenByUserId] IS NOT NULL");
    }
}

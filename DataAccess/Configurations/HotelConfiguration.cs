using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

internal sealed class HotelConfiguration : IEntityTypeConfiguration<Hotel>
{
    public void Configure(EntityTypeBuilder<Hotel> builder)
    {
        builder.ToTable("Hotels", table =>
        {
            table.HasCheckConstraint("CK_Hotels_TaxPercent", "[TaxPercent] BETWEEN 0 AND 100");
            table.HasCheckConstraint("CK_Hotels_CancellationWindowDays", "[CancellationWindowDays] BETWEEN 0 AND 365");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(Hotel.NameMaxLength);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(Hotel.NameMaxLength);
        builder.Property(x => x.Address).IsRequired().HasMaxLength(Hotel.AddressMaxLength);
        builder.Property(x => x.TimeZoneId).IsRequired().HasMaxLength(Hotel.TimeZoneIdMaxLength);
        builder.Property(x => x.TaxPercent).HasPrecision(5, 2);
        // Never generated: otherwise EF leaves out 0 days or "inactive" on insert and the table default wins.
        builder.Property(x => x.CancellationWindowDays).HasDefaultValue(2).ValueGeneratedNever();
        builder.Property(x => x.IsActive).HasDefaultValue(true).ValueGeneratedNever();
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.NormalizedName).IsUnique();
    }
}

internal sealed class RoomTypeConfiguration : IEntityTypeConfiguration<RoomType>
{
    public void Configure(EntityTypeBuilder<RoomType> builder)
    {
        builder.ToTable("RoomTypes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(RoomType.NameMaxLength);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(RoomType.NameMaxLength);
        builder.HasIndex(x => x.NormalizedName).IsUnique();
    }
}

internal sealed class AmenityConfiguration : IEntityTypeConfiguration<Amenity>
{
    public void Configure(EntityTypeBuilder<Amenity> builder)
    {
        builder.ToTable("Amenities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).IsRequired().HasMaxLength(Amenity.NameMaxLength);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(Amenity.NameMaxLength);
        builder.HasIndex(x => x.NormalizedName).IsUnique();
    }
}

internal sealed class RoomAmenityConfiguration : IEntityTypeConfiguration<RoomAmenity>
{
    public void Configure(EntityTypeBuilder<RoomAmenity> builder)
    {
        builder.ToTable("RoomAmenities");
        builder.HasKey(x => new { x.RoomId, x.AmenityId });
        builder.HasOne(x => x.Room).WithMany(x => x.RoomAmenities).HasForeignKey(x => x.RoomId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.Amenity).WithMany(x => x.RoomAmenities).HasForeignKey(x => x.AmenityId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.AmenityId);
    }
}

internal sealed class HotelRoomConfiguration : IEntityTypeConfiguration<HotelRoom>
{
    public void Configure(EntityTypeBuilder<HotelRoom> builder)
    {
        // Name and Details stay nvarchar(max) so that no legacy value is truncated; the service limits new ones.
        // Rate, size and occupancy are service rules because legacy rows may break them.
        builder.Property(x => x.RegularRate).HasPrecision(18, 2);
        builder.Property(x => x.SqrFt).HasPrecision(18, 2);
        builder.Property(x => x.NormalizedName).IsRequired().HasMaxLength(HotelRoom.NormalizedNameMaxLength);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasOne(x => x.Hotel).WithMany(x => x.Rooms).HasForeignKey(x => x.HotelId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.RoomType).WithMany(x => x.Rooms).HasForeignKey(x => x.RoomTypeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.RoomTypeId);
        builder.HasIndex(x => new { x.HotelId, x.NormalizedName }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class HotelRoomImageConfiguration : IEntityTypeConfiguration<HotelRoomImage>
{
    public void Configure(EntityTypeBuilder<HotelRoomImage> builder)
    {
        // LegacyUrl is the renamed RoomImageUrl column: nvarchar(max), null.
        builder.Property(x => x.FileName).HasMaxLength(HotelRoomImage.FileNameMaxLength);
        builder.HasOne(x => x.HotelRoom).WithMany(x => x.HotelRoomImages).HasForeignKey(x => x.RoomId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

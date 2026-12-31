using DataAccess.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace DataAccess.Data
{
    public class CoreDbContext : IdentityDbContext<ApplicationUser>
    {
        public CoreDbContext(DbContextOptions<CoreDbContext> options) : base(options)
        { }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            //populate Identity tables
            builder.ApplyConfiguration(new ApplicationUserConfiguration());
            builder.Entity<IdentityRole>().ToTable("Role");

            builder.ApplyConfiguration(new HotelConfiguration());
            builder.ApplyConfiguration(new RoomTypeConfiguration());
            builder.ApplyConfiguration(new AmenityConfiguration());
            builder.ApplyConfiguration(new RoomAmenityConfiguration());
            builder.ApplyConfiguration(new HotelRoomConfiguration());
            builder.ApplyConfiguration(new HotelRoomImageConfiguration());
            builder.ApplyConfiguration(new BookingConfiguration());
            builder.ApplyConfiguration(new BookingStatusChangeConfiguration());
            builder.ApplyConfiguration(new EmailMessageConfiguration());
            builder.ApplyConfiguration(new ReviewConfiguration());
            builder.ApplyConfiguration(new UpgradeRunConfiguration());
        }

        public DbSet<Hotel> Hotels { get; set; } = null!;
        public DbSet<RoomType> RoomTypes { get; set; } = null!;
        public DbSet<Amenity> Amenities { get; set; } = null!;
        public DbSet<RoomAmenity> RoomAmenities { get; set; } = null!;
        public DbSet<HotelRoom> HotelRooms { get; set; } = null!;
        public DbSet<HotelRoomImage> HotelRoomImages { get; set; } = null!;
        public DbSet<Booking> Bookings { get; set; } = null!;
        public DbSet<BookingStatusChange> BookingStatusChanges { get; set; } = null!;
        public DbSet<EmailMessage> EmailMessages { get; set; } = null!;
        public DbSet<Review> Reviews { get; set; } = null!;
        public DbSet<UpgradeRun> UpgradeRuns { get; set; } = null!;
    }
}

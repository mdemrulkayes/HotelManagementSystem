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

            // SQL Server default, stated so that EF does not warn. No schema change.
            builder.Entity<HotelRoom>().Property(x => x.RegularRate).HasPrecision(18, 2);
            builder.Entity<HotelRoom>().Property(x => x.SqrFt).HasPrecision(18, 2);

            builder.ApplyConfiguration(new UpgradeRunConfiguration());
        }

        public DbSet<HotelRoom> HotelRooms { get; set; } = null!;
        public DbSet<HotelRoomImage> HotelRoomImages { get; set; } = null!;
        public DbSet<RoomOrderDetails> RoomOrderDetails { get; set; } = null!;
        public DbSet<UpgradeRun> UpgradeRuns { get; set; } = null!;
    }
}

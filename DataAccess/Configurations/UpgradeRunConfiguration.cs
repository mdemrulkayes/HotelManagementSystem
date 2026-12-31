using DataAccess.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataAccess.Configurations;

internal sealed class UpgradeRunConfiguration : IEntityTypeConfiguration<UpgradeRun>
{
    public void Configure(EntityTypeBuilder<UpgradeRun> builder)
    {
        builder.ToTable("UpgradeRuns");
        builder.HasKey(x => x.Step);
        builder.Property(x => x.Step).HasMaxLength(UpgradeRun.StepMaxLength);
        builder.Property(x => x.Report).IsRequired();
    }
}

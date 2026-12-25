using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Application.Services;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class CronMonitorConfiguration : IEntityTypeConfiguration<CronMonitor>
{
    public void Configure(EntityTypeBuilder<CronMonitor> builder)
    {
        builder.HasIndex(m => new { m.ProjectId, m.Slug, m.Environment }).IsUnique();
        builder.HasIndex(m => m.NextExpectedAt);

        builder.Property(m => m.Slug).HasMaxLength(CheckInUpdate.MaxSlugLength);
        builder.Property(m => m.Environment).HasMaxLength(CheckInUpdate.MaxEnvironmentLength);
        builder.Property(m => m.Schedule).HasMaxLength(CheckInUpdate.MaxScheduleLength);
        builder.Property(m => m.TimeZone).HasMaxLength(CheckInUpdate.MaxTimeZoneLength);

        builder.HasOne(m => m.Project)
            .WithMany()
            .HasForeignKey(m => m.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

[ExcludeFromCodeCoverage]
internal class CronCheckInConfiguration : IEntityTypeConfiguration<CronCheckIn>
{
    public void Configure(EntityTypeBuilder<CronCheckIn> builder)
    {
        builder.HasIndex(c => new { c.MonitorId, c.StartedAt });
        builder.HasIndex(c => new { c.MonitorId, c.CheckInId });
        builder.HasIndex(c => c.StartedAt).HasFilter("\"Status\" = 0").HasDatabaseName("IX_CronCheckIns_Running");

        builder.Property(c => c.Release).HasMaxLength(CheckInUpdate.MaxReleaseLength);

        builder.HasOne(c => c.Monitor)
            .WithMany(m => m.CheckIns)
            .HasForeignKey(c => c.MonitorId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

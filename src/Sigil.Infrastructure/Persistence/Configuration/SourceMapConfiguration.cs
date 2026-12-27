using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class SourceMapConfiguration : IEntityTypeConfiguration<SourceMap>
{
    public void Configure(EntityTypeBuilder<SourceMap> builder)
    {
        // Two builds of one release have the same files with other debug IDs, and events of both arrive
        builder.HasIndex(e => new { e.ReleaseId, e.MinifiedFilePath }).IsUnique().HasFilter("\"DebugId\" IS NULL");
        // Releases share the files that did not change between them
        builder.HasIndex(e => new { e.ProjectId, e.DebugId, e.ReleaseId }).IsUnique().HasFilter("\"DebugId\" IS NOT NULL");
        builder.HasOne(e => e.Project)
            .WithMany()
            .HasForeignKey(e => e.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(e => e.Release)
            .WithMany(r => r.SourceMaps)
            .HasForeignKey(e => e.ReleaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class DebugFileConfiguration : IEntityTypeConfiguration<DebugFile>
{
    public void Configure(EntityTypeBuilder<DebugFile> builder)
    {
        builder.HasIndex(f => new { f.ProjectId, f.Checksum, f.DebugId }).IsUnique();
        builder.HasIndex(f => new { f.ProjectId, f.DebugId });
    }
}

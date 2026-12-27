using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

/// <summary>Has no reference to the project, as the row has to stay until its file is deleted.</summary>
[ExcludeFromCodeCoverage]
internal class UploadChunkConfiguration : IEntityTypeConfiguration<UploadChunk>
{
    public void Configure(EntityTypeBuilder<UploadChunk> builder)
    {
        builder.HasIndex(c => new { c.ProjectId, c.Checksum }).IsUnique();
        builder.HasIndex(c => c.CreatedAt);
        builder.Ignore(c => c.StorageKey);
    }
}

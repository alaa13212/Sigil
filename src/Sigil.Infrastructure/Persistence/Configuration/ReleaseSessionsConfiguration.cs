using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Application.Services;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class ReleaseSessionsConfiguration : IEntityTypeConfiguration<ReleaseSessions>
{
    public void Configure(EntityTypeBuilder<ReleaseSessions> builder)
    {
        builder.HasKey(s => new { s.ReleaseId, s.Environment, s.Hour });
        builder.Property(s => s.Environment).HasMaxLength(SessionUpdate.MaxEnvironmentLength);

        builder.HasOne(s => s.Release)
            .WithMany()
            .HasForeignKey(s => s.ReleaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

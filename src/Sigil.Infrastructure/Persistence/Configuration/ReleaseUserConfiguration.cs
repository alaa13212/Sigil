using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Application.Services;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class ReleaseUserConfiguration : IEntityTypeConfiguration<ReleaseUser>
{
    public void Configure(EntityTypeBuilder<ReleaseUser> builder)
    {
        builder.HasKey(u => new { u.ReleaseId, u.Environment, u.UserHash });
        builder.Property(u => u.Environment).HasMaxLength(SessionUpdate.MaxEnvironmentLength);

        builder.HasOne(u => u.Release)
            .WithMany()
            .HasForeignKey(u => u.ReleaseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

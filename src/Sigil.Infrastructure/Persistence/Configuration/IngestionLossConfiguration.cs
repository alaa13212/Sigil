using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class IngestionLossConfiguration : IEntityTypeConfiguration<IngestionLoss>
{
    public void Configure(EntityTypeBuilder<IngestionLoss> builder)
    {
        builder.HasKey(l => new { l.ProjectId, l.Hour, l.Reason });

        builder.HasOne(l => l.Project)
            .WithMany()
            .HasForeignKey(l => l.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

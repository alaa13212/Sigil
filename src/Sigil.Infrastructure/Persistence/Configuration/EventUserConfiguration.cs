using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

internal class EventUserConfiguration : IEntityTypeConfiguration<EventUser>
{
    public void Configure(EntityTypeBuilder<EventUser> builder)
    {
        // The same person in two projects is two rows, so that a project only shows what its own events said
        builder.HasKey(e => new { e.ProjectId, e.UniqueIdentifier });

        builder.HasMany(e => e.Events)
            .WithOne(e => e.User)
            .HasForeignKey(e => new { e.ProjectId, e.UserId });
        
        builder.Property(e => e.Data)
            .HasColumnType("jsonb");
    }
}
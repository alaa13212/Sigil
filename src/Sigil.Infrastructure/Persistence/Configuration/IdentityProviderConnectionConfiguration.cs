using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class IdentityProviderConnectionConfiguration : IEntityTypeConfiguration<IdentityProviderConnection>
{
    public void Configure(EntityTypeBuilder<IdentityProviderConnection> builder)
    {
        builder.ToTable("IdentityProviderConnections");

        builder.HasMany(c => c.GroupMappings)
            .WithOne(m => m.IdentityProviderConnection)
            .HasForeignKey(m => m.IdentityProviderConnectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(c => c.Links)
            .WithOne(l => l.Connection)
            .HasForeignKey(l => l.ConnectionId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

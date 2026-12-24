using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class IdentityProviderLinkConfiguration : IEntityTypeConfiguration<IdentityProviderLink>
{
    public void Configure(EntityTypeBuilder<IdentityProviderLink> builder)
    {
        builder.ToTable("IdentityProviderLinks");
        builder.HasKey(l => l.UserId);

        builder.HasOne(l => l.User)
            .WithOne(u => u.IdentityProviderLink)
            .HasForeignKey<IdentityProviderLink>(l => l.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

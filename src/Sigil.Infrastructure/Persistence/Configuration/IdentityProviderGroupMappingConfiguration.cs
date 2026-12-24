using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class IdentityProviderGroupMappingConfiguration : IEntityTypeConfiguration<IdentityProviderGroupMapping>
{
    public void Configure(EntityTypeBuilder<IdentityProviderGroupMapping> builder)
    {
        builder.ToTable("IdentityProviderGroupMappings");
    }
}

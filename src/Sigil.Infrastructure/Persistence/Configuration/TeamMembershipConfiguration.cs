using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

internal class TeamMembershipConfiguration : IEntityTypeConfiguration<TeamMembership>
{
    public void Configure(EntityTypeBuilder<TeamMembership> builder)
    {
        builder.HasKey(e => new { e.UserId, e.TeamId });

        builder.HasOne<IdentityProviderConnection>()
            .WithMany()
            .HasForeignKey(e => e.IdentityProviderConnectionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
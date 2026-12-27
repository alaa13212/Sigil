using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Sigil.Application.Services;
using Sigil.Domain.Entities;

namespace Sigil.Infrastructure.Persistence.Configuration;

[ExcludeFromCodeCoverage]
internal class EventAttachmentConfiguration : IEntityTypeConfiguration<EventAttachment>
{
    public void Configure(EntityTypeBuilder<EventAttachment> builder)
    {
        builder.HasIndex(a => a.EventId);
        builder.HasIndex(a => new { a.ProjectId, a.ReceivedAt });
        builder.HasIndex(a => a.ReceivedAt);

        builder.Property(a => a.EventId).HasMaxLength(AttachmentUpload.MaxEventIdLength);
        builder.Property(a => a.Name).HasMaxLength(AttachmentUpload.MaxNameLength);
        builder.Property(a => a.ContentType).HasMaxLength(AttachmentUpload.MaxContentTypeLength);
        builder.Property(a => a.StorageKey).HasMaxLength(200);
    }
}

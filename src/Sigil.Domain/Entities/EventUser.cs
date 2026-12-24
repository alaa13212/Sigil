using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Sigil.Domain.Entities;

/// <summary>Somebody the events of one project name. Projects do not share them, as their teams may differ.</summary>
public class EventUser
{
    [ForeignKey(nameof(Project))]
    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    [StringLength(64)]
    public required string UniqueIdentifier { get; set; }
    
    [MaxLength(200)]
    public string? Identifier { get; set; }

    [MaxLength(100)]
    public string? Username { get; set; }

    [MaxLength(200)]
    public string? Email { get; set; }

    [MaxLength(45)]
    public string? IpAddress { get; set; }
    
    public Dictionary<string, string>? Data { get; set; } = new();

    public ICollection<CapturedEvent> Events { get; set; } = [];
}
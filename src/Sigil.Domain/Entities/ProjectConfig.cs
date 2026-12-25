using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Sigil.Domain.Entities;

public class ProjectConfig
{
    [ForeignKey(nameof(Project))]
    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    [MaxLength(100)]
    public required string Key { get; set; }

    [MaxLength(MaxValueLength)]
    public string? Value { get; set; }

    public const int MaxValueLength = 20_000;

    public DateTime UpdatedAt { get; set; }
}

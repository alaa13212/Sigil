using System.ComponentModel.DataAnnotations;

namespace Sigil.Domain.Entities;

/// <summary>
/// Lets a build upload source maps and debug files to one project, and nothing else. Only the hash of the secret is stored.
/// </summary>
public class UploadToken
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    [MaxLength(100)]
    public required string Name { get; set; }

    /// <summary>SHA-256 of the token, in hexadecimal.</summary>
    [MaxLength(64)]
    public required string TokenHash { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

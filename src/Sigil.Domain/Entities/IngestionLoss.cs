using Sigil.Domain.Enums;

namespace Sigil.Domain.Entities;

/// <summary>Requests of a project that were turned away within one hour, or events its SDKs dropped, for one reason.</summary>
public class IngestionLoss
{
    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>Start of the hour (UTC).</summary>
    public DateTime Hour { get; set; }

    public IngestionLossReason Reason { get; set; }
    public int Count { get; set; }
}

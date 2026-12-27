using Sigil.Domain.Enums;

namespace Sigil.Application.Interfaces;

/// <summary>Counts the requests that are turned away, and the events that the SDKs could not send. Counting is cheap, as it happens most when the server is busy.</summary>
public interface IIngestionLossRecorder
{
    void Record(int projectId, IngestionLossReason reason, int count = 1);
}

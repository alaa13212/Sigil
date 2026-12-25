using Sigil.Application.Services;

namespace Sigil.Application.Interfaces;

/// <summary>Takes what scheduled jobs report about their runs.</summary>
public interface ICheckInRecorder
{
    /// <summary>Returns <c>false</c> when more arrived than could be stored in time.</summary>
    bool Record(int projectId, CheckInUpdate update);
}

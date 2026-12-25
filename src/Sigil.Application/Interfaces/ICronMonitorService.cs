using Sigil.Application.Models;
using Sigil.Application.Models.Monitors;

namespace Sigil.Application.Interfaces;

/// <summary>Scheduled jobs of a project and their runs.</summary>
public interface ICronMonitorService
{
    /// <summary>All jobs of a project, the failing ones first.</summary>
    Task<List<CronMonitorResponse>> GetMonitorsAsync(int projectId);

    Task<CronMonitorResponse?> GetMonitorAsync(int projectId, int monitorId);

    /// <summary>Runs of a job, the latest first.</summary>
    Task<PagedResponse<CronCheckInResponse>> GetCheckInsAsync(int projectId, int monitorId, int page = 1, int pageSize = 50);

    /// <summary>Forgets a job. It is back with its next report.</summary>
    Task<bool> DeleteAsync(int projectId, int monitorId);
}

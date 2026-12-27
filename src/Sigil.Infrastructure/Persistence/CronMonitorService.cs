using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.Monitors;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Infrastructure.Persistence;

internal class CronMonitorService(SigilDbContext dbContext) : ICronMonitorService
{
    private const int RecentCheckIns = 30;

    public Task<List<CronMonitorResponse>> GetMonitorsAsync(int projectId) =>
        dbContext.CronMonitors
            .Where(m => m.ProjectId == projectId)
            .OrderByDescending(m => m.Status == CronMonitorStatus.Failing).ThenBy(m => m.Slug).ThenBy(m => m.Environment)
            .Select(ToResponse)
            .ToListAsync();

    public Task<CronMonitorResponse?> GetMonitorAsync(int projectId, int monitorId) =>
        dbContext.CronMonitors
            .Where(m => m.ProjectId == projectId && m.Id == monitorId)
            .Select(ToResponse)
            .FirstOrDefaultAsync();

    public async Task<PagedResponse<CronCheckInResponse>> GetCheckInsAsync(int projectId, int monitorId, int page = 1, int pageSize = 50)
    {
        var checkIns = dbContext.CronCheckIns.Where(c => c.MonitorId == monitorId && c.Monitor!.ProjectId == projectId);
        var total = await checkIns.CountAsync();
        var items = await checkIns
            .OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CronCheckInResponse(c.Id, c.Status, c.IsLate, c.ExpectedAt, c.StartedAt, c.FinishedAt, c.DurationSeconds, c.Release))
            .ToListAsync();
        return new PagedResponse<CronCheckInResponse>(items, total, page, pageSize);
    }

    public async Task<bool> DeleteAsync(int projectId, int monitorId) =>
        await dbContext.CronMonitors.Where(m => m.ProjectId == projectId && m.Id == monitorId).ExecuteDeleteAsync() > 0;

    private static readonly Expression<Func<CronMonitor, CronMonitorResponse>> ToResponse = m => new CronMonitorResponse(
        m.Id, m.ProjectId, m.Slug, m.Environment, m.ScheduleType, m.Schedule, m.TimeZone, m.MarginMinutes, m.MaxRuntimeMinutes,
        m.FailureThreshold, m.RecoveryThreshold, m.Status, m.FailingSince, m.LastCheckInAt, m.NextExpectedAt,
        m.CheckIns
            .OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Id)
            .Take(RecentCheckIns)
            .OrderBy(c => c.StartedAt).ThenBy(c => c.Id)
            .Select(c => new CronCheckInResponse(c.Id, c.Status, c.IsLate, c.ExpectedAt, c.StartedAt, c.FinishedAt, c.DurationSeconds, c.Release))
            .ToList());
}

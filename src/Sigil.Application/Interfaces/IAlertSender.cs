using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Interfaces;

public interface IAlertSender
{
    AlertChannelType Channel { get; }
    Task<bool> SendAsync(AlertRule rule, Issue issue, string issueUrl);

    /// <summary>Tells about a run of a scheduled job that failed, or that did not start or end in time.</summary>
    Task<bool> SendAsync(AlertRule rule, CronMonitor monitor, CronCheckIn failure, string monitorUrl);
}

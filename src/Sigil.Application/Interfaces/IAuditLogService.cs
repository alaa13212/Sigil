using Sigil.Application.Models;
using Sigil.Application.Models.AuditLog;

namespace Sigil.Application.Interfaces;

/// <summary>Reads the audit log, newest first.</summary>
public interface IAuditLogService
{
    /// <param name="projectId">Only entries of this project, or <c>null</c> for the whole instance.</param>
    /// <param name="search">Part of the name of a person, a project or what was changed.</param>
    Task<PagedResponse<AuditLogEntryResponse>> GetAsync(int? projectId, string? search = null, int page = 1, int pageSize = 50);
}

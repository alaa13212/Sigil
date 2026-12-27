using Microsoft.EntityFrameworkCore;
using Sigil.Application.Interfaces;
using Sigil.Application.Models;
using Sigil.Application.Models.AuditLog;

namespace Sigil.Infrastructure.Persistence;

internal class AuditLogService(SigilDbContext dbContext) : IAuditLogService
{
    public async Task<PagedResponse<AuditLogEntryResponse>> GetAsync(int? projectId, string? search = null, int page = 1, int pageSize = 50)
    {
        var entries = dbContext.AuditLog.AsQueryable();
        if (projectId is not null) entries = entries.Where(e => e.ProjectId == projectId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            string text = search.Trim().ToLowerInvariant();
            entries = entries.Where(e => e.UserName.ToLower().Contains(text) || e.Subject.ToLower().Contains(text) ||
                                         e.SubjectName.ToLower().Contains(text) || (e.ProjectName != null && e.ProjectName.ToLower().Contains(text)));
        }

        int total = await entries.CountAsync();
        var items = await entries
            .OrderByDescending(e => e.Timestamp).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AuditLogEntryResponse(e.Id, e.Timestamp, e.UserName, e.Action, e.Subject, e.SubjectName, e.ProjectId, e.ProjectName, e.Changes))
            .ToListAsync();
        return new PagedResponse<AuditLogEntryResponse>(items, total, page, pageSize);
    }
}

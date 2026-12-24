using Sigil.Application.Models.Projects;
using Sigil.Domain.Entities;
using Sigil.Domain.Enums;

namespace Sigil.Application.Interfaces;

public interface IProjectService
{
    // DTO access (UI/API)
    Task<List<ProjectResponse>> GetProjectListAsync();
    Task<ProjectDetailResponse?> GetProjectDetailAsync(int id);
    Task<List<ProjectOverviewResponse>> GetAllProjectOverviewsAsync(int windowDays = 7);

    /// <summary>Users who can see the project: the members of its team, and every administrator.</summary>
    Task<List<ProjectMemberResponse>> GetProjectMembersAsync(int projectId);

    // Mutations
    Task<Project> CreateProjectAsync(string name, Platform platform, int? teamId = null);
    Task<Project> UpdateProjectAsync(int projectId, string name);
    Task<bool> DeleteProjectAsync(int projectId);
    Task<string> RotateApiKeyAsync(int projectId);
}

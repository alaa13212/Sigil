using Sigil.Application.Authorization;
using Sigil.Application.Interfaces;
using Sigil.Application.Models.Projects;

namespace Sigil.Server.Client.Services;

/// <summary>The projects the signed-in user can open, loaded once and shared by the navigation and the page headers.</summary>
public sealed class ProjectDirectory(IProjectService projectService, AccessDirectory access)
{
    private Task<List<ProjectResponse>>? _projects;

    /// <summary>Raised when the list was reloaded after a project was created or renamed.</summary>
    public event Action? Changed;

    public async Task<IReadOnlyList<ProjectResponse>> GetAllAsync()
    {
        _projects ??= projectService.GetProjectListAsync();
        try
        {
            var projects = await _projects;
            var allowed = await access.GetAsync();
            return projects.Where(p => allowed.OnProject(p.Id, SigilPermissions.CanViewProject)).ToList();
        }
        catch (HttpRequestException)
        {
            _projects = null;
            return [];
        }
    }

    public async Task<string?> GetNameAsync(int projectId) =>
        (await GetAllAsync()).FirstOrDefault(p => p.Id == projectId)?.Name;

    public void Refresh()
    {
        _projects = null;
        access.Refresh();
        Changed?.Invoke();
    }
}

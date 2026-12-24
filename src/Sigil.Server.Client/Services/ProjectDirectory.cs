using Sigil.Application.Interfaces;
using Sigil.Application.Models.Projects;

namespace Sigil.Server.Client.Services;

/// <summary>The projects the signed-in user can open, loaded once and shared by the navigation and the page headers.</summary>
public sealed class ProjectDirectory(IProjectService projectService)
{
    private Task<List<ProjectResponse>>? _projects;

    /// <summary>Raised when the list was reloaded after a project was created or renamed.</summary>
    public event Action? Changed;

    public async Task<IReadOnlyList<ProjectResponse>> GetAllAsync()
    {
        _projects ??= projectService.GetProjectListAsync();
        try
        {
            return await _projects;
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
        Changed?.Invoke();
    }
}

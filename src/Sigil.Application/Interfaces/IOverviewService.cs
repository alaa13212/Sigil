using Sigil.Application.Models.Overview;

namespace Sigil.Application.Interfaces;

/// <summary>What the overview of a project or a team shows besides its issues.</summary>
public interface IOverviewService
{
    /// <summary>What kept the events of a project from arriving.</summary>
    Task<IngestionProblems> GetIngestionProblemsAsync(int projectId);

    /// <summary>The projects of a team that the current user can see, those that need the most attention first.</summary>
    /// <param name="days">Length of the trailing window the counts cover.</param>
    Task<List<TeamProjectOverview>> GetTeamProjectsAsync(int teamId, int days = 7);
}

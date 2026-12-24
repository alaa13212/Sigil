using Sigil.Application.Models.Recommendations;

namespace Sigil.Application.Interfaces;

public interface IRecommendationService
{
    Task<int> GetRecommendationCountAsync(int projectId);
    Task<List<ProjectRecommendationResponse>> GetRecommendationsAsync(int projectId);

    /// <summary>Checks a project again: adds what applies now, and removes what no longer does.</summary>
    Task RunAnalyzersAsync(int projectId);

    Task DismissAsync(int recommendationId);
}

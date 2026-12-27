namespace Sigil.Application.Authorization;

/// <summary>Things that belong to one project and are addressed by their own id, without naming the project.</summary>
public enum ProjectResource
{
    Issue,
    Event,
    Attachment,
    Release,
    MergeSet,
    ReingestionJob,
    Recommendation,
    SharedLink,
}

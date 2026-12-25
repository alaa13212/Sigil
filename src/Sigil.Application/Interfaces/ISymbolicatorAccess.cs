namespace Sigil.Application.Interfaces;

/// <summary>Lets the separate service that reads debug files fetch those of one project from Sigil.</summary>
public interface ISymbolicatorAccess
{
    string TokenFor(int projectId);
    bool IsValid(int projectId, string token);
}

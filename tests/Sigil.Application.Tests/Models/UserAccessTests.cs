using Sigil.Application.Authorization;
using Sigil.Application.Models.Auth;
using Sigil.Domain.Enums;

namespace Sigil.Application.Tests.Models;

public class UserAccessTests
{
    private const int Mine = 1;
    private const int Theirs = 2;

    private static UserAccess With(TeamRole role) =>
        new(false, new Dictionary<int, TeamRole> { [Mine] = role }, new Dictionary<int, TeamRole> { [Mine] = role });

    [Theory]
    [InlineData(TeamRole.Member, true, false, false)]
    [InlineData(TeamRole.Admin, true, true, false)]
    [InlineData(TeamRole.Owner, true, true, true)]
    public void OnProject_FollowsTheRoleInItsTeam(TeamRole role, bool edits, bool manages, bool deletes)
    {
        var access = With(role);

        access.OnProject(Mine, SigilPermissions.CanViewProject).Should().BeTrue();
        access.OnProject(Mine, SigilPermissions.CanEditIssue).Should().Be(edits);
        access.OnProject(Mine, SigilPermissions.CanManageProject).Should().Be(manages);
        access.OnProject(Mine, SigilPermissions.CanDeleteProject).Should().Be(deletes);
    }

    [Theory]
    [InlineData(TeamRole.Member, false, false)]
    [InlineData(TeamRole.Admin, true, false)]
    [InlineData(TeamRole.Owner, true, true)]
    public void OnTeam_FollowsTheRoleInTheTeam(TeamRole role, bool manages, bool managesOwners)
    {
        With(role).OnTeam(Mine, SigilPermissions.CanViewTeam).Should().BeTrue();
        With(role).OnTeam(Mine, SigilPermissions.CanManageTeam).Should().Be(manages);
        With(role).OnTeam(Mine, SigilPermissions.CanManageTeamOwners).Should().Be(managesOwners);
    }

    [Fact]
    public void WithoutARole_NothingIsAllowed()
    {
        var access = With(TeamRole.Owner);

        access.OnProject(Theirs, SigilPermissions.CanViewProject).Should().BeFalse();
        access.OnTeam(Theirs, SigilPermissions.CanViewTeam).Should().BeFalse();
    }

    [Fact]
    public void AnAdministrator_IsAllowedEverywhere()
    {
        var access = new UserAccess(true, new Dictionary<int, TeamRole>(), new Dictionary<int, TeamRole>());

        access.OnProject(Theirs, SigilPermissions.CanDeleteProject).Should().BeTrue();
        access.OnTeam(Theirs, SigilPermissions.CanManageTeam).Should().BeTrue();
    }

    [Fact]
    public void AnInstancePermission_IsNotGrantedByATeamRole() =>
        With(TeamRole.Owner).OnTeam(Mine, SigilPermissions.CanAccessAdmin).Should().BeFalse();
}

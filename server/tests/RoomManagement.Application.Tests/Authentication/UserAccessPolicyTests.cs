using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class UserAccessPolicyTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    private static Actor Someone(UserRole role) => new(Guid.NewGuid(), role);

    [Theory]
    [InlineData(UserRole.Member)]
    [InlineData(UserRole.FacilityManager)]
    [InlineData(UserRole.Admin)]
    public void TheOwner_MayAlwaysAct(UserRole role) =>
        Assert.Null(UserAccessPolicy.CheckOwner(new Actor(Owner, role), Owner));

    [Fact]
    public void WithoutALogin_NothingIsOpen()
    {
        var owner = UserAccessPolicy.CheckOwner(null, Owner, UserRole.FacilityManager);
        var role = UserAccessPolicy.CheckRole(null, UserRole.FacilityManager);

        Assert.Equal(ErrorType.Unauthorized, owner!.Type);
        Assert.Equal("login_required", owner.Code);
        Assert.Equal("login_required", role!.Code);
    }

    [Theory]
    [InlineData(UserRole.Member)]
    [InlineData(UserRole.FacilityManager)]
    public void SomeoneElse_IsForbidden_UnlessTheirRoleIsNamed(UserRole role)
    {
        var denied = UserAccessPolicy.CheckOwner(Someone(role), Owner);

        Assert.Equal(ErrorType.Forbidden, denied!.Type);
        Assert.Equal("forbidden", denied.Code);
        Assert.Null(UserAccessPolicy.CheckOwner(Someone(role), Owner, role));
    }

    [Fact]
    public void AnAdmin_MayDoEverything()
    {
        Assert.Null(UserAccessPolicy.CheckOwner(Someone(UserRole.Admin), Owner));
        Assert.Null(UserAccessPolicy.CheckRole(Someone(UserRole.Admin)));
        Assert.Null(UserAccessPolicy.CheckRole(Someone(UserRole.Admin), UserRole.FacilityManager));
    }

    [Theory]
    [InlineData(UserRole.Member, false)]
    [InlineData(UserRole.FacilityManager, true)]
    public void ARoleRule_LetsOnlyTheNamedRolesIn(UserRole role, bool allowed)
    {
        var denied = UserAccessPolicy.CheckRole(Someone(role), UserRole.FacilityManager);

        Assert.Equal(allowed ? null : "forbidden", denied?.Code);
    }

    [Fact]
    public void ARuleWithoutRoles_IsForAdminsOnly() =>
        Assert.Equal("forbidden", UserAccessPolicy.CheckRole(Someone(UserRole.FacilityManager))!.Code);
}

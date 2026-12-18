using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Users;

/// <summary>Giving roles, deactivating and reactivating.</summary>
public class AdministrationHandlerTests : BookingTestBase
{
    private UpdateUserHandler Update() => new(Users, UnitOfWork, new UpdateUserRequestValidator());

    [Fact]
    public async Task AnAdmin_CanMakeSomeoneAFacilityManager()
    {
        var user = SeedUser();

        var result = await Update().HandleAsync(user.Id, new("Jan", UserRole.FacilityManager), TestActors.Admin.UserId, Ct);

        Assert.Equal(UserRole.FacilityManager, result.Value.Role);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Theory]
    [InlineData(UserRole.Member)]
    [InlineData(UserRole.FacilityManager)]
    public async Task AnAdmin_CannotGiveUpTheirOwnRole(UserRole role)
    {
        var admin = SeedUser();
        admin.Update("Jan", UserRole.Admin);

        var result = await Update().HandleAsync(admin.Id, new("Jan", role), admin.Id, Ct);

        Assert.Equal("own_admin_account", result.Error!.Code);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task AnAdmin_CanRenameThemselves()
    {
        var admin = SeedUser();
        admin.Update("Jan", UserRole.Admin);

        var result = await Update().HandleAsync(admin.Id, new("Jan W.", UserRole.Admin), admin.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jan W.", admin.DisplayName);
    }

    [Fact]
    public async Task AnAdmin_CannotDeactivateThemselves()
    {
        var admin = SeedUser();

        var result = await new DeactivateUserHandler(Users, UnitOfWork).HandleAsync(admin.Id, admin.Id, Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.True(admin.IsActive);
    }

    [Fact]
    public async Task ADeactivatedUser_CanBeReactivated()
    {
        var user = SeedUser(active: false);

        var result = await new ActivateUserHandler(Users, UnitOfWork).HandleAsync(user.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(user.IsActive);
    }

    [Fact]
    public async Task ADeactivatedRoom_CanBeReactivated()
    {
        var room = SeedRoom(active: false);

        var result = await new ActivateRoomHandler(Rooms, UnitOfWork).HandleAsync(room.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(room.IsActive);
    }

    [Fact]
    public async Task ActivatingSomethingUnknown_IsNotFound()
    {
        var user = await new ActivateUserHandler(Users, UnitOfWork).HandleAsync(Guid.NewGuid(), Ct);
        var room = await new ActivateRoomHandler(Rooms, UnitOfWork).HandleAsync(Guid.NewGuid(), Ct);

        Assert.Equal("user_not_found", user.Error!.Code);
        Assert.Equal("room_not_found", room.Error!.Code);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }
}

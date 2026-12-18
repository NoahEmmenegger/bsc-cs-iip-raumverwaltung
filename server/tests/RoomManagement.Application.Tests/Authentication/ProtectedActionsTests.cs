using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

/// <summary>
/// What is done to a user's card, PIN and bookings. Each of these handlers asks <see cref="UserAccessPolicy"/>; this
/// makes sure none of them forgets to, and pins down which roles may act for someone else.
/// </summary>
public class ProtectedActionsTests : BookingTestBase
{
    public enum ProtectedAction
    {
        AssignCard,
        RemoveCard,
        SetPin,
        CreateBooking,
        CancelBooking,
        DeleteBooking,
    }

    public static IEnumerable<object[]> AllActions =>
        Enum.GetValues<ProtectedAction>().Select(action => new object[] { action });

    /// <summary>Does the action to the owner (or to their booking), as the given caller.</summary>
    private async Task<Result> RunAsync(
        ProtectedAction action, User owner, Booking booking, Actor? caller, bool unknownTarget = false)
    {
        var userId = unknownTarget ? Guid.NewGuid() : owner.Id;
        var bookingId = unknownTarget ? Guid.NewGuid() : booking.Id;

        return action switch
        {
            ProtectedAction.AssignCard => await new AssignCardHandler(Users, Pins, UnitOfWork, new AssignCardRequestValidator())
                .HandleAsync(userId, new("a-new-card"), caller, Ct),
            ProtectedAction.RemoveCard => await new RemoveCardHandler(Users, Pins, UnitOfWork)
                .HandleAsync(userId, caller, Ct),
            ProtectedAction.SetPin => await new SetPinHandler(Users, Pins, UnitOfWork, Clock, new SetPinRequestValidator())
                .HandleAsync(userId, new(TestPin.Hash(owner.CardId!.Value, "1234")), caller, Ct),
            ProtectedAction.CreateBooking => await new CreateBookingHandler(
                    Rooms, Users, Bookings, UnitOfWork, new CreateBookingRequestValidator(), Clock, Tickets)
                .HandleAsync(booking.RoomId, new(userId, End, End.AddHours(1)), caller, Ct),
            ProtectedAction.CancelBooking => await new CancelBookingHandler(Bookings, UnitOfWork)
                .HandleAsync(bookingId, caller, Ct),
            ProtectedAction.DeleteBooking => await new DeleteBookingHandler(Bookings, UnitOfWork)
                .HandleAsync(bookingId, caller, Ct),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private (User Owner, Booking Booking) Arrange()
    {
        var owner = SeedUser();
        return (owner, SeedBooking(SeedRoom(), owner));
    }

    private void AssertNothingChanged(Booking booking)
    {
        Assert.Equal(0, UnitOfWork.SaveCount);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.Single(Bookings.Items);
        Assert.Empty(Pins.Items);
    }

    [Theory]
    [MemberData(nameof(AllActions))]
    public async Task WithoutALogin_ItIsRefused_AndNothingChanges(ProtectedAction action)
    {
        var (owner, booking) = Arrange();

        var result = await RunAsync(action, owner, booking, caller: null);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("login_required", result.Error.Code);
        AssertNothingChanged(booking);
    }

    [Theory]
    [MemberData(nameof(AllActions))]
    public async Task AsAnotherMember_ItIsForbidden_AndNothingChanges(ProtectedAction action)
    {
        var (owner, booking) = Arrange();
        var other = SeedUser("anna@example.com");

        var result = await RunAsync(action, owner, booking, TestActors.As(other));

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal("forbidden", result.Error.Code);
        AssertNothingChanged(booking);
    }

    [Theory]
    [MemberData(nameof(AllActions))]
    public async Task AsTheOwner_ItWorks(ProtectedAction action)
    {
        var (owner, booking) = Arrange();

        var result = await RunAsync(action, owner, booking, TestActors.As(owner));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Theory]
    [MemberData(nameof(AllActions))]
    public async Task AsAnAdmin_ItWorks(ProtectedAction action)
    {
        var (owner, booking) = Arrange();

        var result = await RunAsync(action, owner, booking, TestActors.Admin);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Theory]
    [InlineData(ProtectedAction.AssignCard, false)]
    [InlineData(ProtectedAction.RemoveCard, false)]
    [InlineData(ProtectedAction.SetPin, false)]
    [InlineData(ProtectedAction.CreateBooking, true)]
    [InlineData(ProtectedAction.CancelBooking, true)]
    [InlineData(ProtectedAction.DeleteBooking, false)]
    public async Task AFacilityManager_LooksAfterBookings_ButNotAfterCardsAndPins_AndDeletesNoRecords(
        ProtectedAction action, bool allowed)
    {
        var (owner, booking) = Arrange();

        var result = await RunAsync(action, owner, booking, new Actor(Guid.NewGuid(), UserRole.FacilityManager));

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal("forbidden", result.Error!.Code);
            AssertNothingChanged(booking);
        }
    }

    [Theory]
    [InlineData(ProtectedAction.AssignCard)]
    [InlineData(ProtectedAction.RemoveCard)]
    [InlineData(ProtectedAction.SetPin)]
    [InlineData(ProtectedAction.CancelBooking)]
    [InlineData(ProtectedAction.DeleteBooking)]
    public async Task AnUnknownTarget_IsNotFound(ProtectedAction action)
    {
        var (owner, booking) = Arrange();

        var result = await RunAsync(action, owner, booking, TestActors.Admin, unknownTarget: true);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }
}

using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Users;

public class UserHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeUserRepository _users = new();
    private readonly FakeUserPinRepository _pins = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeClock _clock = new(Now);

    private CreateUserHandler CreateHandler() =>
        new(_users, _unitOfWork, _clock, new CreateUserRequestValidator());

    private UpdateUserHandler UpdateHandler() => new(_users, _unitOfWork, new UpdateUserRequestValidator());

    private AssignCardHandler AssignCardHandler() =>
        new(_users, _pins, _unitOfWork, new AssignCardRequestValidator());

    private RemoveCardHandler RemoveCardHandler() =>
        new(_users, _pins, _unitOfWork);

    /// <summary>A PIN for the user's card, as it is stored after they defined it.</summary>
    private UserPin SeedPin(User user)
    {
        var pin = UserPin.Create(user.Id, TestPin.Hash(user.CardId!.Value, "1234"), Now);
        _pins.Add(pin);
        return pin;
    }

    private User SeedUser(
        string email = "jan@example.com", UserRole role = UserRole.Member, bool active = true,
        string? card = null, string displayName = "Jan")
    {
        var user = User.Create(email, displayName, role, Now);
        if (card is not null) user.AssignCard(CardId.Create(card));
        if (!active) user.Deactivate();
        _users.Add(user);
        return user;
    }

    // ---- create ----

    [Fact]
    public async Task Create_ValidRequest_PersistsAndReturnsDto()
    {
        var result = await CreateHandler().HandleAsync(new("Jan@Example.com", " Jan ", UserRole.Admin), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("jan@example.com", result.Value.Email);
        Assert.Equal("Jan", result.Value.DisplayName);
        Assert.Equal(UserRole.Admin, result.Value.Role);
        Assert.Null(result.Value.CardId);
        Assert.True(result.Value.IsActive);
        Assert.Equal(Now, result.Value.CreatedAt);
        Assert.Single(_users.Items);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_WithCard_StoresTheNormalizedCard()
    {
        var result = await CreateHandler().HandleAsync(new("jan@example.com", "Jan", UserRole.Member, " 04A2245B "), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("04a2245b", result.Value.CardId);
        Assert.Equal(CardId.Create("04a2245b"), Assert.Single(_users.Items).CardId);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_InvalidCard_ReturnsFieldError_AndPersistsNothing()
    {
        var result = await CreateHandler().HandleAsync(new("jan@example.com", "Jan", UserRole.Member, "has space"), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(CreateUserRequest.CardId), result.Error.ValidationErrors!.Keys);
        Assert.Empty(_users.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_CardOfAnotherUser_ReturnsConflictNamingThatUser_AndPersistsNothing()
    {
        SeedUser("anna@example.com", card: "04a2245b", displayName: "Anna");

        var result = await CreateHandler().HandleAsync(new("jan@example.com", "Jan", UserRole.Member, "04A2245B"), Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("card_in_use", result.Error.Code);
        Assert.Contains("Anna", result.Error.Message);
        Assert.Single(_users.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_InvalidRequest_ReturnsFieldErrors_AndPersistsNothing()
    {
        var result = await CreateHandler().HandleAsync(new("not-an-email", "", (UserRole)42), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        var fields = result.Error.ValidationErrors!.Keys;
        Assert.Contains(nameof(CreateUserRequest.Email), fields);
        Assert.Contains(nameof(CreateUserRequest.DisplayName), fields);
        Assert.Contains(nameof(CreateUserRequest.Role), fields);
        Assert.Empty(_users.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Create_DuplicateEmail_IgnoringCase_ReturnsConflict()
    {
        SeedUser("jan@example.com");

        var result = await CreateHandler().HandleAsync(new(" JAN@example.com", "Other", UserRole.Member), Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("user_email_taken", result.Error.Code);
        Assert.Single(_users.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    // ---- get ----

    [Fact]
    public async Task Get_Existing_ReturnsDto()
    {
        var user = SeedUser();

        var result = await new GetUserHandler(_users).HandleAsync(user.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, result.Value.Id);
    }

    [Fact]
    public async Task Get_UserWithCard_ReturnsItsCardId()
    {
        var user = SeedUser(card: "04a2245b");

        var result = await new GetUserHandler(_users).HandleAsync(user.Id, Ct);

        Assert.Equal("04a2245b", result.Value.CardId);
    }

    [Fact]
    public async Task Get_Unknown_ReturnsNotFound()
    {
        var result = await new GetUserHandler(_users).HandleAsync(Guid.NewGuid(), Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user_not_found", result.Error.Code);
    }

    [Fact]
    public async Task Get_ValueOfFailedResult_Throws()
    {
        var result = await new GetUserHandler(_users).HandleAsync(Guid.NewGuid(), Ct);

        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    // ---- list ----

    [Fact]
    public async Task List_NoFilter_ReturnsAll()
    {
        SeedUser("a@example.com");
        SeedUser("b@example.com", active: false);

        var result = await new ListUsersHandler(_users).HandleAsync(new ListUsersQuery(), Ct);

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task List_ActiveOnlyAndRole_FiltersResults()
    {
        SeedUser("member@example.com", UserRole.Member);
        SeedUser("admin@example.com", UserRole.Admin);
        SeedUser("inactive-admin@example.com", UserRole.Admin, active: false);
        var handler = new ListUsersHandler(_users);

        var activeOnly = await handler.HandleAsync(new ListUsersQuery(ActiveOnly: true), Ct);
        var admins = await handler.HandleAsync(new ListUsersQuery(Role: UserRole.Admin), Ct);
        var activeAdmins = await handler.HandleAsync(new ListUsersQuery(true, UserRole.Admin), Ct);

        Assert.Equal(2, activeOnly.Count);
        Assert.Equal(2, admins.Count);
        Assert.Equal("admin@example.com", Assert.Single(activeAdmins).Email);
    }

    // ---- update ----

    [Fact]
    public async Task Update_ValidRequest_ChangesUserAndSaves()
    {
        var user = SeedUser();

        var result = await UpdateHandler().HandleAsync(user.Id, new("Jan W.", UserRole.Admin), TestActors.Admin.UserId, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jan W.", result.Value.DisplayName);
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Update_KeepsTheCard()
    {
        var user = SeedUser(card: "04a2245b");

        var result = await UpdateHandler().HandleAsync(user.Id, new("Jan W.", UserRole.Admin), TestActors.Admin.UserId, Ct);

        Assert.Equal("04a2245b", result.Value.CardId);
        Assert.Equal(CardId.Create("04a2245b"), user.CardId);
    }

    [Fact]
    public async Task Update_InvalidRequest_ReturnsValidationError_AndKeepsUser()
    {
        var user = SeedUser();

        var result = await UpdateHandler().HandleAsync(user.Id, new("   ", UserRole.Admin), TestActors.Admin.UserId, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(UpdateUserRequest.DisplayName), result.Error.ValidationErrors!.Keys);
        Assert.Equal("Jan", user.DisplayName);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Update_Unknown_ReturnsNotFound()
    {
        var result = await UpdateHandler().HandleAsync(Guid.NewGuid(), new("Jan", UserRole.Member), TestActors.Admin.UserId, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    // ---- deactivate ----

    [Fact]
    public async Task Deactivate_Existing_DeactivatesAndSaves()
    {
        var user = SeedUser();

        var result = await new DeactivateUserHandler(_users, _unitOfWork).HandleAsync(user.Id, TestActors.Admin.UserId, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(user.IsActive);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task Deactivate_AlreadyInactive_IsIdempotent()
    {
        var user = SeedUser(active: false);

        var result = await new DeactivateUserHandler(_users, _unitOfWork).HandleAsync(user.Id, TestActors.Admin.UserId, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(user.IsActive);
    }

    [Fact]
    public async Task Deactivate_Unknown_ReturnsNotFound()
    {
        var result = await new DeactivateUserHandler(_users, _unitOfWork).HandleAsync(Guid.NewGuid(), TestActors.Admin.UserId, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    // ---- assign card ----

    [Fact]
    public async Task AssignCard_ValidRequest_SetsNormalizedCardAndSaves()
    {
        var user = SeedUser();

        var result = await AssignCardHandler().HandleAsync(user.Id, new(" 04A2245B "), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(CardId.Create("04a2245b"), user.CardId);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task AssignCard_ReplacesTheUsersExistingCard()
    {
        var user = SeedUser(card: "old-card");

        var result = await AssignCardHandler().HandleAsync(user.Id, new("new-card"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(CardId.Create("new-card"), user.CardId);
    }

    [Fact]
    public async Task AssignCard_SameCardAgain_Succeeds()
    {
        var user = SeedUser(card: "04a2245b");

        var result = await AssignCardHandler().HandleAsync(user.Id, new("04A2245B"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(CardId.Create("04a2245b"), user.CardId);
    }

    [Fact]
    public async Task AssignCard_CardOfAnotherUser_ReturnsConflictNamingThatUser_AndChangesNothing()
    {
        var other = SeedUser("anna@example.com", card: "04a2245b", displayName: "Anna");
        var user = SeedUser("jan@example.com");

        var result = await AssignCardHandler().HandleAsync(user.Id, new("04a2245b"), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("card_in_use", result.Error.Code);
        Assert.Contains("Anna", result.Error.Message);
        Assert.Null(user.CardId);
        Assert.Equal(CardId.Create("04a2245b"), other.CardId);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    public async Task AssignCard_InvalidCardId_ReturnsValidationError(string cardId)
    {
        var user = SeedUser();

        var result = await AssignCardHandler().HandleAsync(user.Id, new(cardId), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(AssignCardRequest.CardId), result.Error.ValidationErrors!.Keys);
        Assert.Null(user.CardId);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task AssignCard_UnknownUser_ReturnsNotFound()
    {
        var result = await AssignCardHandler().HandleAsync(Guid.NewGuid(), new("04a2245b"), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user_not_found", result.Error.Code);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    // ---- remove card ----

    [Fact]
    public async Task RemoveCard_UserWithCard_ClearsItAndSaves()
    {
        var user = SeedUser(card: "04a2245b");

        var result = await RemoveCardHandler().HandleAsync(user.Id, TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(user.CardId);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task RemoveCard_UserWithoutCard_IsIdempotent()
    {
        var user = SeedUser();

        var result = await RemoveCardHandler().HandleAsync(user.Id, TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Null(user.CardId);
    }

    [Fact]
    public async Task RemoveCard_UnknownUser_ReturnsNotFound()
    {
        var result = await RemoveCardHandler().HandleAsync(Guid.NewGuid(), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task RemoveCard_FromAnInactiveUser_FreesTheCardForSomeoneElse()
    {
        var leaver = SeedUser("leaver@example.com", active: false, card: "04a2245b");
        var newcomer = SeedUser("newcomer@example.com");
        var blocked = await AssignCardHandler().HandleAsync(newcomer.Id, new("04a2245b"), TestActors.Admin, Ct);
        Assert.Equal("card_in_use", blocked.Error!.Code); // a deactivated user keeps their card

        await RemoveCardHandler().HandleAsync(leaver.Id, TestActors.Admin, Ct);
        var result = await AssignCardHandler().HandleAsync(newcomer.Id, new("04a2245b"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(CardId.Create("04a2245b"), newcomer.CardId);
        Assert.Null(leaver.CardId);
    }

    // ---- the PIN belongs to the card ----

    [Fact]
    public async Task AssignCard_ADifferentCard_RemovesThePin_BecauseItWasDefinedForTheOldCard()
    {
        var user = SeedUser(card: "old-card");
        SeedPin(user);

        var result = await AssignCardHandler().HandleAsync(user.Id, new("new-card"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(CardId.Create("new-card"), user.CardId);
        Assert.Empty(_pins.Items);
    }

    [Fact]
    public async Task AssignCard_TheSameCardAgain_KeepsThePin()
    {
        var user = SeedUser(card: "04a2245b");
        var pin = SeedPin(user);

        var result = await AssignCardHandler().HandleAsync(user.Id, new("04A2245B"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Same(pin, Assert.Single(_pins.Items));
    }

    [Fact]
    public async Task AssignCard_AFirstCard_HasNoPinToRemove()
    {
        var user = SeedUser();
        user.RemoveCard();

        var result = await AssignCardHandler().HandleAsync(user.Id, new("04a2245b"), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(_pins.Items);
    }

    [Fact]
    public async Task AssignCard_ACardOfAnotherUser_IsRefused_AndKeepsThePin()
    {
        SeedUser("anna@example.com", card: "04a2245b", displayName: "Anna");
        var user = SeedUser("jan@example.com", card: "old-card");
        var pin = SeedPin(user);

        var result = await AssignCardHandler().HandleAsync(user.Id, new("04a2245b"), TestActors.Admin, Ct);

        Assert.Equal("card_in_use", result.Error!.Code);
        Assert.Same(pin, Assert.Single(_pins.Items));
        Assert.Equal(CardId.Create("old-card"), user.CardId);
    }

    [Fact]
    public async Task RemoveCard_RemovesThePin_AndLeavesThePinsOfOthers()
    {
        var user = SeedUser("jan@example.com", card: "04a2245b");
        var other = SeedUser("anna@example.com", card: "77ff0011");
        SeedPin(user);
        var othersPin = SeedPin(other);

        var result = await RemoveCardHandler().HandleAsync(user.Id, TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Same(othersPin, Assert.Single(_pins.Items));
    }
}

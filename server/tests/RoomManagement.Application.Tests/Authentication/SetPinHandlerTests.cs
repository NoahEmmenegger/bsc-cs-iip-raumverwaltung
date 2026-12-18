using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class SetPinHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeUserRepository _users = new();
    private readonly FakeUserPinRepository _pins = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeClock _clock = new(Now);

    private SetPinHandler Handler() =>
        new(_users, _pins, _unitOfWork, _clock, new SetPinRequestValidator());

    private User SeedUser(string? card = "04a2245b")
    {
        var user = User.Create("jan@example.com", "Jan", UserRole.Member, Now);
        if (card is not null) user.AssignCard(CardId.Create(card));
        _users.Add(user);
        return user;
    }

    private static string Hash(string pin, string card = "04a2245b") => TestPin.Hash(card, pin);

    [Fact]
    public async Task UserWithACard_GetsTheirPin_AndItIsSaved()
    {
        var user = SeedUser();
        _clock.UtcNow = Now.AddMinutes(3);

        var result = await Handler().HandleAsync(user.Id, new(Hash("1234")), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        var pin = Assert.Single(_pins.Items);
        Assert.Equal(user.Id, pin.UserId);
        Assert.Equal(_clock.UtcNow, pin.SetAt);
        Assert.Equal(PinCheckResult.Verified, pin.Check(Hash("1234"), _clock.UtcNow));
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task APinInUpperCaseHexadecimal_IsTheSamePin()
    {
        var user = SeedUser();

        await Handler().HandleAsync(user.Id, new(Hash("1234").ToUpperInvariant()), TestActors.Admin, Ct);

        Assert.Equal(PinCheckResult.Verified, Assert.Single(_pins.Items).Check(Hash("1234"), Now));
    }

    [Fact]
    public async Task ANewPin_ReplacesTheOldOne_AndLiftsTheLockAndTheCounter()
    {
        var user = SeedUser();
        var existing = UserPin.Create(user.Id, Hash("1234"), Now);
        _pins.Add(existing);
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            existing.Check(Hash("0000"), Now);
        Assert.True(existing.IsLocked(Now));

        var result = await Handler().HandleAsync(user.Id, new(Hash("9876")), TestActors.Admin, Ct);

        Assert.True(result.IsSuccess);
        Assert.Same(existing, Assert.Single(_pins.Items));
        Assert.False(existing.IsLocked(Now));
        Assert.Equal(0, existing.FailedAttempts);
        Assert.Equal(PinCheckResult.Wrong, existing.Check(Hash("1234"), Now));
        Assert.Equal(PinCheckResult.Verified, existing.Check(Hash("9876"), Now));
    }

    [Fact]
    public async Task UserWithoutACard_ReturnsConflict_AndSavesNothing()
    {
        var user = SeedUser(card: null);

        var result = await Handler().HandleAsync(user.Id, new(Hash("1234")), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("card_required", result.Error.Code);
        Assert.Empty(_pins.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task UnknownUser_ReturnsNotFound()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), new(Hash("1234")), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user_not_found", result.Error.Code);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself instead of its hash
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public async Task AValueThatIsNotASha256Hash_ReturnsAValidationError_AndKeepsTheOldPin(string pinHash)
    {
        var user = SeedUser();
        var existing = UserPin.Create(user.Id, Hash("1234"), Now);
        _pins.Add(existing);

        var result = await Handler().HandleAsync(user.Id, new(pinHash), TestActors.Admin, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(SetPinRequest.PinHash), result.Error.ValidationErrors!.Keys);
        Assert.Equal(PinCheckResult.Verified, existing.Check(Hash("1234"), Now));
        Assert.Equal(0, _unitOfWork.SaveCount);
    }
}

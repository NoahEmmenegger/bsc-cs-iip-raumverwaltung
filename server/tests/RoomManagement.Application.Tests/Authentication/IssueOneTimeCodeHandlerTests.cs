using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class IssueOneTimeCodeHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeUserRepository _users = new();
    private readonly FakeOneTimeCodeRepository _codes = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeClock _clock = new(Now);

    private IssueOneTimeCodeHandler Handler() => new(_users, _codes, _unitOfWork, _clock);

    private User SeedUser(string email = "jan@example.com", bool active = true)
    {
        var user = User.Create(email, "Jan", UserRole.Member, Now);
        if (!active) user.Deactivate();
        _users.Add(user);
        return user;
    }

    [Fact]
    public async Task ActiveUser_GetsACodeWithItsTimes_AndItIsPersisted()
    {
        var user = SeedUser();

        var result = await Handler().HandleAsync(user.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(OneTimeCode.IsWellFormed(result.Value.Code));
        Assert.Equal(Now, result.Value.CreatedAt);
        Assert.Equal(Now + OneTimeCode.ValidFor, result.Value.ExpiresAt);
        Assert.Equal((int)OneTimeCode.ValidFor.TotalSeconds, result.Value.ExpiresInSeconds);
        var stored = Assert.Single(_codes.Items);
        Assert.Equal(user.Id, stored.UserId);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task TheIssuedCode_IsNotStoredInClearText_ButCanBeRedeemed()
    {
        var user = SeedUser();

        var result = await Handler().HandleAsync(user.Id, Ct);

        var stored = Assert.Single(_codes.Items);
        Assert.DoesNotContain(result.Value.Code, stored.CodeHash);
        Assert.True(stored.TryRedeem(result.Value.Code, Now));
    }

    [Fact]
    public async Task IssuingAgain_ReplacesTheCode_InsteadOfAddingAnother()
    {
        var user = SeedUser();
        await Handler().HandleAsync(user.Id, Ct);
        _clock.UtcNow = Now.AddSeconds(30);

        var second = await Handler().HandleAsync(user.Id, Ct);

        var stored = Assert.Single(_codes.Items);
        Assert.Equal(_clock.UtcNow, second.Value.CreatedAt);
        Assert.Equal(_clock.UtcNow + OneTimeCode.ValidFor, second.Value.ExpiresAt);
        Assert.True(stored.TryRedeem(second.Value.Code, _clock.UtcNow));
        Assert.Equal(2, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task IssuingAgain_InvalidatesTheOldCode()
    {
        var user = SeedUser();
        var first = await Handler().HandleAsync(user.Id, Ct);
        string secondCode;
        do
        {
            secondCode = (await Handler().HandleAsync(user.Id, Ct)).Value.Code;
        }
        while (secondCode == first.Value.Code); // a random code can repeat; then there is no old code to check

        var stored = Assert.Single(_codes.Items);
        Assert.False(stored.TryRedeem(first.Value.Code, Now));
        Assert.True(stored.TryRedeem(secondCode, Now));
    }

    [Fact]
    public async Task EachUser_GetsTheirOwnCode()
    {
        var jan = SeedUser("jan@example.com");
        var anna = SeedUser("anna@example.com");

        await Handler().HandleAsync(jan.Id, Ct);
        await Handler().HandleAsync(anna.Id, Ct);

        Assert.Equal(2, _codes.Items.Count);
        Assert.Equal([jan.Id, anna.Id], _codes.Items.Select(c => c.UserId));
    }

    [Fact]
    public async Task UnknownUser_ReturnsNotFound_AndStoresNothing()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Equal("user_not_found", result.Error.Code);
        Assert.Empty(_codes.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task InactiveUser_ReturnsConflict_AndStoresNothing()
    {
        var user = SeedUser(active: false);

        var result = await Handler().HandleAsync(user.Id, Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("user_inactive", result.Error.Code);
        Assert.Empty(_codes.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }
}

using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class AuthenticateNfcHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeUserRepository _users = new();
    private readonly FakeOneTimeCodeRepository _codes = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeClock _clock = new(Now);

    private AuthenticateNfcHandler Handler(IUnitOfWork? unitOfWork = null) =>
        new(_users, _codes, unitOfWork ?? _unitOfWork, _clock, new NfcAuthRequestValidator());

    private IssueOneTimeCodeHandler IssueHandler() => new(_users, _codes, _unitOfWork, _clock);

    private User SeedUser(string email = "jan@example.com", string displayName = "Jan Walker", bool active = true)
    {
        var user = User.Create(email, displayName, UserRole.Admin, Now);
        if (!active) user.Deactivate();
        _users.Add(user);
        return user;
    }

    /// <summary>Issues a code the way the API does and returns it; saves made while issuing are not counted.</summary>
    private async Task<string> IssueCodeAsync(User user)
    {
        var result = await IssueHandler().HandleAsync(user.Id, Ct);
        Assert.True(result.IsSuccess);
        return result.Value.Code;
    }

    private Task<Result<NfcAuthResult>> Authenticate(Guid userId, string code) =>
        Handler().HandleAsync(new NfcAuthRequest(code, userId), Ct);

    private static string WrongCodeFor(string code) => code == "000000" ? "000001" : "000000";

    private static void AssertRefused(Result<NfcAuthResult> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_code", result.Error.Code);
    }

    // ---- success ----

    [Fact]
    public async Task RightCode_AuthenticatesTheUser_AndUsesTheCodeUp()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        _clock.UtcNow = Now.AddSeconds(20);

        var result = await Authenticate(user.Id, code);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, result.Value.UserId);
        Assert.Equal("Jan Walker", result.Value.DisplayName);
        Assert.Equal(UserRole.Admin, result.Value.Role);
        Assert.Equal(_clock.UtcNow, Assert.Single(_codes.Items).UsedAt);
    }

    [Fact]
    public async Task RightCode_SavesTheUseOfTheCode()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        var savesBefore = _unitOfWork.SaveCount;

        await Authenticate(user.Id, code);

        Assert.Equal(savesBefore + 1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task CodeUsedAtTheLastMomentBeforeItExpires_StillWorks()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        _clock.UtcNow = Assert.Single(_codes.Items).ExpiresAt.AddTicks(-1);

        var result = await Authenticate(user.Id, code);

        Assert.True(result.IsSuccess);
    }

    // ---- refused ----

    [Fact]
    public async Task UsingTheCodeAgain_IsRefused()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        Assert.True((await Authenticate(user.Id, code)).IsSuccess);

        var second = await Authenticate(user.Id, code);

        AssertRefused(second);
    }

    [Theory]
    [InlineData(60)] // the moment it expires
    [InlineData(61)]
    [InlineData(3600)]
    public async Task ExpiredCode_IsRefused_AndStaysUnused(int secondsAfterIssue)
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        _clock.UtcNow = Now.AddSeconds(secondsAfterIssue);
        var savesBefore = _unitOfWork.SaveCount;

        var result = await Authenticate(user.Id, code);

        AssertRefused(result);
        Assert.Null(Assert.Single(_codes.Items).UsedAt);
        Assert.Equal(savesBefore, _unitOfWork.SaveCount); // nothing to record for a code that can no longer be used
    }

    [Fact]
    public async Task WrongCode_IsRefused_AndCountedAgainstTheCode()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);

        var result = await Authenticate(user.Id, WrongCodeFor(code));

        AssertRefused(result);
        var stored = Assert.Single(_codes.Items);
        Assert.Equal(1, stored.FailedAttempts);
        Assert.Null(stored.UsedAt);
    }

    [Fact]
    public async Task AfterAWrongGuess_TheRightCodeStillWorks()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        await Authenticate(user.Id, WrongCodeFor(code));

        var result = await Authenticate(user.Id, code);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task AfterTooManyWrongGuesses_EvenTheRightCodeIsRefused()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        for (var i = 0; i < OneTimeCode.MaxFailedAttempts; i++)
            AssertRefused(await Authenticate(user.Id, WrongCodeFor(code)));

        var result = await Authenticate(user.Id, code);

        AssertRefused(result);
        Assert.Null(Assert.Single(_codes.Items).UsedAt);
    }

    [Fact]
    public async Task AfterBeingLockedOut_AFreshCodeWorks()
    {
        var user = SeedUser();
        var oldCode = await IssueCodeAsync(user);
        for (var i = 0; i < OneTimeCode.MaxFailedAttempts; i++)
            await Authenticate(user.Id, WrongCodeFor(oldCode));

        var newCode = await IssueCodeAsync(user);
        var result = await Authenticate(user.Id, newCode);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ACodeIssuedToAnotherUser_IsRefused_AndLeavesTheOtherCodeUsable()
    {
        var jan = SeedUser("jan@example.com");
        var anna = SeedUser("anna@example.com");
        var janCode = await IssueCodeAsync(jan);
        var annaCode = await IssueCodeAsync(anna);
        if (janCode == annaCode)
            annaCode = await IssueCodeAsync(anna); // the two random codes happened to be equal; draw another

        var result = await Authenticate(anna.Id, janCode);

        AssertRefused(result);
        Assert.Equal(1, _codes.Items.Single(c => c.UserId == anna.Id).FailedAttempts);
        Assert.Equal(0, _codes.Items.Single(c => c.UserId == jan.Id).FailedAttempts);
        Assert.True((await Authenticate(jan.Id, janCode)).IsSuccess);
    }

    [Fact]
    public async Task UnknownUser_IsRefusedLikeAWrongCode()
    {
        var result = await Authenticate(Guid.NewGuid(), "123456");

        AssertRefused(result);
    }

    [Fact]
    public async Task UserWithoutACode_IsRefusedLikeAWrongCode()
    {
        var user = SeedUser();

        var result = await Authenticate(user.Id, "123456");

        AssertRefused(result);
        Assert.Empty(_codes.Items);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task InactiveUser_IsRefused_AndTheCodeIsNotUsedUp()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        user.Deactivate();

        var result = await Authenticate(user.Id, code);

        AssertRefused(result);
        Assert.Null(Assert.Single(_codes.Items).UsedAt);
    }

    [Fact]
    public async Task WhenAConcurrentRequestChangedTheCodeFirst_TheRequestIsRefused()
    {
        var user = SeedUser();
        var code = await IssueCodeAsync(user);
        var unitOfWork = new ConflictingUnitOfWork();

        var result = await Handler(unitOfWork).HandleAsync(new NfcAuthRequest(code, user.Id), Ct);

        AssertRefused(result);
        Assert.Equal(1, unitOfWork.SaveAttempts);
    }

    // ---- invalid requests ----

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    public async Task MalformedCode_ReturnsAValidationError_AndIsNotCounted(string code)
    {
        var user = SeedUser();
        var issued = await IssueCodeAsync(user);
        var savesBefore = _unitOfWork.SaveCount;

        var result = await Authenticate(user.Id, code);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(NfcAuthRequest.Code), result.Error.ValidationErrors!.Keys);
        Assert.Equal(0, Assert.Single(_codes.Items).FailedAttempts);
        Assert.Equal(savesBefore, _unitOfWork.SaveCount);
        Assert.True((await Authenticate(user.Id, issued)).IsSuccess);
    }

    [Fact]
    public async Task EmptyUserId_ReturnsAValidationError()
    {
        var result = await Authenticate(Guid.Empty, "123456");

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(nameof(NfcAuthRequest.UserId), result.Error.ValidationErrors!.Keys);
    }

    private sealed class ConflictingUnitOfWork : IUnitOfWork
    {
        public int SaveAttempts { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken, Guid? verifiedActorUserId = null)
        {
            SaveAttempts++;
            return Task.FromException(new DataConflictException("concurrent_update", "Changed by another request."));
        }
    }
}

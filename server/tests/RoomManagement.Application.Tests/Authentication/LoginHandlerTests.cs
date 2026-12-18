using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class LoginHandlerTests : BookingTestBase
{
    private const string Password = "correct horse";

    private readonly SpyHasher _spy;

    public LoginHandlerTests() => _spy = new SpyHasher(Hasher);

    private LoginHandler Handler() =>
        new(Users, Credentials, Sessions, _spy, UnitOfWork, Clock, new LoginRequestValidator());

    /// <summary>A user who registered: they have a password.</summary>
    private (User User, UserCredential Credential) SeedMember(string email = "jan@example.com", bool active = true)
    {
        var user = SeedUser(email, active: active);
        return (user, SeedCredential(user, Password));
    }

    private static LoginRequest Login(string email = "jan@example.com", string password = Password) => new(email, password);

    // ---- logging in ----

    [Fact]
    public async Task TheRightPassword_StartsASession()
    {
        var (user, credential) = SeedMember();

        var result = await Handler().HandleAsync(Login(), Ct);

        Assert.True(result.IsSuccess);
        var session = Assert.Single(Sessions.Items);
        Assert.Equal(user.Id, session.UserId);
        Assert.Equal(Session.HashToken(result.Value.Token), session.TokenHash);
        Assert.Equal(Clock.UtcNow + Session.Lifetime, session.ExpiresAt);
        Assert.Equal(user.Id, result.Value.Session.User.Id);
        Assert.Equal(session.ExpiresAt, result.Value.Session.ExpiresAt);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Equal(1, UnitOfWork.SaveCount); // the session and the reset of the counter are saved together
        Assert.Equal(1, _spy.Verifications);
    }

    [Theory]
    [InlineData("JAN@EXAMPLE.COM")]
    [InlineData("  jan@example.com  ")]
    public async Task TheEmail_IsNotCaseSensitive_AndSurroundingSpacesDoNotMatter(string email)
    {
        SeedMember();

        var result = await Handler().HandleAsync(Login(email), Ct);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ThePassword_IsNotTrimmed_AndIsCaseSensitive()
    {
        SeedMember();

        var spaced = await Handler().HandleAsync(Login(password: " " + Password), Ct);
        var upper = await Handler().HandleAsync(Login(password: Password.ToUpperInvariant()), Ct);
        var exact = await Handler().HandleAsync(Login(), Ct);

        Assert.Equal("invalid_credentials", spaced.Error!.Code);
        Assert.Equal("invalid_credentials", upper.Error!.Code);
        Assert.True(exact.IsSuccess);
    }

    [Fact]
    public async Task EveryLogin_StartsASessionOfItsOwn()
    {
        SeedMember();

        var first = await Handler().HandleAsync(Login(), Ct);
        var second = await Handler().HandleAsync(Login(), Ct);

        Assert.NotEqual(first.Value.Token, second.Value.Token);
        Assert.Equal(2, Sessions.Items.Count);
    }

    [Fact]
    public async Task ASuccessfulLogin_CleansUpExpiredSessions()
    {
        var (user, _) = SeedMember();
        Sessions.Add(Session.Start(user.Id, Start.AddDays(-30), out _));

        await Handler().HandleAsync(Login(), Ct);

        Assert.Equal(1, Sessions.DeleteExpiredCalls);
        Assert.Single(Sessions.Items); // the expired one is gone, the new one is there
    }

    // ---- refusing ----

    [Fact]
    public async Task AWrongPassword_IsRefused_AndCounted()
    {
        var (_, credential) = SeedMember();

        var result = await Handler().HandleAsync(Login(password: "wrong horse"), Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_credentials", result.Error.Code);
        Assert.Equal(1, credential.FailedAttempts);
        Assert.Empty(Sessions.Items);
        Assert.Equal(1, UnitOfWork.SaveCount); // the attempt is stored
    }

    [Fact]
    public async Task EveryWayToFail_IsAnsweredTheSame()
    {
        SeedMember("jan@example.com");
        SeedMember("inactive@example.com", active: false);
        SeedUser("nopassword@example.com");

        var wrongPassword = await Handler().HandleAsync(Login(password: "wrong horse"), Ct);
        var unknownEmail = await Handler().HandleAsync(Login("nobody@example.com"), Ct);
        var malformedEmail = await Handler().HandleAsync(Login("not an email"), Ct);
        var inactive = await Handler().HandleAsync(Login("inactive@example.com"), Ct);
        var withoutPassword = await Handler().HandleAsync(Login("nopassword@example.com"), Ct);

        // Even the text is the same: nothing tells a guesser which part was wrong.
        Assert.Equal(wrongPassword.Error, unknownEmail.Error);
        Assert.Equal(wrongPassword.Error, malformedEmail.Error);
        Assert.Equal(wrongPassword.Error, inactive.Error);
        Assert.Equal(wrongPassword.Error, withoutPassword.Error);
        Assert.Empty(Sessions.Items);
    }

    [Fact]
    public async Task WhenThereIsNothingToCompareWith_ThePasswordIsStillHashed_SoTheAnswerIsNotFaster()
    {
        SeedMember("inactive@example.com", active: false);
        SeedUser("nopassword@example.com");

        await Handler().HandleAsync(Login("nobody@example.com"), Ct);
        await Handler().HandleAsync(Login("not an email"), Ct);
        await Handler().HandleAsync(Login("inactive@example.com"), Ct);
        await Handler().HandleAsync(Login("nopassword@example.com"), Ct);

        Assert.Equal(4, _spy.DummyVerifications);
        Assert.Equal(0, _spy.Verifications);
        Assert.Equal(0, UnitOfWork.SaveCount); // nothing to record
    }

    [Fact]
    public async Task AnInactiveUser_IsRefusedEvenWithTheRightPassword_AndNothingIsCounted()
    {
        var (_, credential) = SeedMember(active: false);

        var result = await Handler().HandleAsync(Login(), Ct);

        Assert.Equal("invalid_credentials", result.Error!.Code);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Empty(Sessions.Items);
    }

    [Theory]
    [InlineData("", "x", nameof(LoginRequest.Email))]
    [InlineData("jan@example.com", "", nameof(LoginRequest.Password))]
    public async Task AMissingEmailOrPassword_IsABadRequest_NotAWrongLogin(string email, string password, string field)
    {
        var (_, credential) = SeedMember();

        var result = await Handler().HandleAsync(Login(email, password), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(field, result.Error.ValidationErrors!.Keys);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Equal(0, _spy.Verifications + _spy.DummyVerifications);
    }

    [Fact]
    public async Task AnAbsurdlyLongPassword_IsRefusedWithoutHashingIt()
    {
        SeedMember();

        var result = await Handler().HandleAsync(Login(password: new string('x', 5000)), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal(0, _spy.Verifications + _spy.DummyVerifications);
    }

    // ---- the limit on wrong passwords ----

    [Fact]
    public async Task AfterFiveWrongPasswords_TheAccountIsLocked()
    {
        var (_, credential) = SeedMember();

        var results = new List<Result<StartedSession>>();
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            results.Add(await Handler().HandleAsync(Login(password: "wrong horse"), Ct));

        Assert.All(results.Take(UserCredential.MaxFailedAttempts - 1), r => Assert.Equal("invalid_credentials", r.Error!.Code));
        var fifth = results[^1].Error!;
        Assert.Equal(ErrorType.TooManyRequests, fifth.Type);
        Assert.Equal("login_locked", fifth.Code);
        Assert.Contains("2026-11-02 09:15:00 UTC", fifth.Message);
        Assert.True(credential.IsLocked(Clock.UtcNow));
    }

    [Fact]
    public async Task WhileLocked_EvenTheRightPasswordIsRefused_NothingIsCounted_AndNoPasswordIsHashed()
    {
        var (_, credential) = SeedMember();
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await Handler().HandleAsync(Login(password: "wrong horse"), Ct);
        var failed = credential.FailedAttempts;
        var lockedUntil = credential.LockedUntil;
        var verifications = _spy.Verifications;
        var saves = UnitOfWork.SaveCount;
        Clock.UtcNow = Clock.UtcNow.AddMinutes(10);

        var right = await Handler().HandleAsync(Login(), Ct);
        var wrong = await Handler().HandleAsync(Login(password: "wrong horse"), Ct);

        Assert.Equal("login_locked", right.Error!.Code);
        Assert.Equal("login_locked", wrong.Error!.Code);
        Assert.Equal(failed, credential.FailedAttempts);
        Assert.Equal(lockedUntil, credential.LockedUntil); // a guesser cannot keep the lock going
        Assert.Equal(verifications, _spy.Verifications);
        Assert.Equal(saves, UnitOfWork.SaveCount);
        Assert.Empty(Sessions.Items);
    }

    [Fact]
    public async Task WhenTheLockIsOver_TheRightPasswordWorksAgain()
    {
        var (_, credential) = SeedMember();
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await Handler().HandleAsync(Login(password: "wrong horse"), Ct);
        Clock.UtcNow = credential.LockedUntil!.Value;

        var result = await Handler().HandleAsync(Login(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Null(credential.LockedUntil);
    }

    [Fact]
    public async Task ARightPassword_ResetsTheCount()
    {
        var (_, credential) = SeedMember();
        for (var i = 0; i < UserCredential.MaxFailedAttempts - 1; i++)
            await Handler().HandleAsync(Login(password: "wrong horse"), Ct);

        await Handler().HandleAsync(Login(), Ct);
        for (var i = 0; i < UserCredential.MaxFailedAttempts - 1; i++)
            await Handler().HandleAsync(Login(password: "wrong horse"), Ct);

        Assert.False(credential.IsLocked(Clock.UtcNow));
        Assert.Equal(UserCredential.MaxFailedAttempts - 1, credential.FailedAttempts);
    }

    [Fact]
    public async Task TheWrongPasswordsOfOneUser_DoNotLockAnother()
    {
        SeedMember("jan@example.com");
        var (_, anna) = SeedMember("anna@example.com");
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await Handler().HandleAsync(Login("jan@example.com", "wrong horse"), Ct);

        var result = await Handler().HandleAsync(Login("anna@example.com"), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, anna.FailedAttempts);
    }

    [Fact]
    public async Task WhenAnotherAttemptWasSavedAtTheSameMoment_ThisOneIsRefused_EvenWithTheRightPassword()
    {
        SeedMember();
        UnitOfWork.FailWith = new DataConflictException("concurrent_update", "The data was changed by another request.");

        var result = await Handler().HandleAsync(Login(), Ct);

        // Guesses made in parallel cannot get past the limit: the database accepts one of them at a time.
        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("invalid_credentials", result.Error.Code);
    }

    [Fact]
    public async Task OtherFailuresOfTheDatabase_AreNotHidden()
    {
        SeedMember();
        UnitOfWork.FailWith = new InvalidOperationException("the database is down");

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler().HandleAsync(Login(), Ct));
    }

    /// <summary>The real hasher that also counts how it was used.</summary>
    private sealed class SpyHasher(IPasswordHasher inner) : IPasswordHasher
    {
        public int Verifications { get; private set; }
        public int DummyVerifications { get; private set; }

        public string Hash(string password) => inner.Hash(password);

        public bool Verify(string password, string? storedHash)
        {
            if (storedHash is null) DummyVerifications++;
            else Verifications++;

            return inner.Verify(password, storedHash);
        }
    }
}

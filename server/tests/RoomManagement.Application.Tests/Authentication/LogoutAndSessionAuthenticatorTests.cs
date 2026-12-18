using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class LogoutAndSessionAuthenticatorTests : BookingTestBase
{
    private LogoutHandler Logout() => new(Sessions, UnitOfWork);

    private SessionAuthenticator Authenticator() => new(Sessions, Clock);

    private (User User, Session Session, string Token) SeedSession(string email = "jan@example.com", bool active = true)
    {
        var user = SeedUser(email, active: active);
        var session = Session.Start(user.Id, Start, out var token);
        Sessions.Add(session);
        return (user, session, token);
    }

    // ---- logging out ----

    [Fact]
    public async Task LoggingOut_EndsTheSession_AndOnlyThatOne()
    {
        var (_, _, token) = SeedSession();
        var (_, other, _) = SeedSession("anna@example.com");

        var result = await Logout().HandleAsync(token, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([other], Sessions.Items);
        Assert.Equal(1, UnitOfWork.SaveCount);
        Assert.Null(await Authenticator().AuthenticateAsync(token, Ct));
    }

    [Fact]
    public async Task LoggingOutTwice_IsNotAnError()
    {
        var (_, _, token) = SeedSession();
        await Logout().HandleAsync(token, Ct);

        var again = await Logout().HandleAsync(token, Ct);

        Assert.True(again.IsSuccess);
        Assert.Equal(1, UnitOfWork.SaveCount); // nothing to save the second time
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public async Task LoggingOutWithoutAValidToken_IsNotAnError_AndChangesNothing(string? token)
    {
        SeedSession();

        var result = await Logout().HandleAsync(token, Ct);

        Assert.True(result.IsSuccess);
        Assert.Single(Sessions.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task LoggingOutAnUnknownToken_IsNotAnError()
    {
        SeedSession();
        Session.Start(Guid.NewGuid(), Start, out var unknown);

        var result = await Logout().HandleAsync(unknown, Ct);

        Assert.True(result.IsSuccess);
        Assert.Single(Sessions.Items);
    }

    [Fact]
    public async Task WhenTheSessionWasRemovedAtTheSameMoment_LoggingOutStillSucceeds()
    {
        var (_, _, token) = SeedSession();
        UnitOfWork.FailWith = new DataConflictException("concurrent_update", "The data was changed by another request.");

        var result = await Logout().HandleAsync(token, Ct);

        Assert.True(result.IsSuccess);
    }

    // ---- recognizing a session ----

    [Fact]
    public async Task ARightToken_IsRecognized()
    {
        var (user, session, token) = SeedSession();

        var found = await Authenticator().AuthenticateAsync(token, Ct);

        Assert.NotNull(found);
        Assert.Equal(user.Id, found.User.Id);
        Assert.Equal("jan@example.com", found.User.Email);
        Assert.Equal(session.ExpiresAt, found.ExpiresAt);
    }

    [Fact]
    public async Task AToken_IsGoodUntilTheMomentTheSessionExpires()
    {
        var (_, session, token) = SeedSession();

        Clock.UtcNow = session.ExpiresAt.AddTicks(-1);
        var justBefore = await Authenticator().AuthenticateAsync(token, Ct);
        Clock.UtcNow = session.ExpiresAt;
        var atTheEnd = await Authenticator().AuthenticateAsync(token, Ct);

        Assert.NotNull(justBefore);
        Assert.Null(atTheEnd);
    }

    [Fact]
    public async Task ATokenThatNoSessionHas_IsNotRecognized()
    {
        SeedSession();
        Session.Start(Guid.NewGuid(), Start, out var unknown);

        Assert.Null(await Authenticator().AuthenticateAsync(unknown, Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public async Task SomethingThatIsNotAToken_IsNotRecognized(string? token)
    {
        SeedSession();

        Assert.Null(await Authenticator().AuthenticateAsync(token, Ct));
    }

    [Fact]
    public async Task TheStoredHash_IsNotAToken()
    {
        var (_, session, _) = SeedSession();

        // Whoever reads the database must not be able to log in with what they read there.
        Assert.Null(await Authenticator().AuthenticateAsync(session.TokenHash, Ct));
        Assert.Null(await Authenticator().AuthenticateAsync(session.TokenHash[..Session.TokenLength], Ct));
    }

    [Fact]
    public async Task ASessionOfAnInactiveUser_IsNotRecognized()
    {
        var (user, _, token) = SeedSession();
        user.Deactivate();

        Assert.Null(await Authenticator().AuthenticateAsync(token, Ct));
    }

    [Fact]
    public async Task ASessionIsNeverBelievedOnTheStrengthOfTheQueryAlone()
    {
        var user = SeedUser();
        var session = Session.Start(user.Id, Start, out var token);
        var inactive = SeedUser("inactive@example.com", active: false);
        var inactiveSession = Session.Start(inactive.Id, Start, out var inactiveToken);
        Clock.UtcNow = session.ExpiresAt.AddDays(1);
        var careless = new CarelessSessionRepository(session, user, inactiveSession, inactive);
        var authenticator = new SessionAuthenticator(careless, Clock);

        // A repository that forgot to filter must not let an expired session or an inactive user through.
        Assert.Null(await authenticator.AuthenticateAsync(token, Ct));
        Clock.UtcNow = Start;
        Assert.Null(await authenticator.AuthenticateAsync(inactiveToken, Ct));
        Assert.NotNull(await authenticator.AuthenticateAsync(token, Ct));
    }

    // ---- who is logged in ----

    [Fact]
    public void WithoutASession_NobodyIsLoggedIn()
    {
        var result = new GetCurrentSessionHandler().Handle(null);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
        Assert.Equal("login_required", result.Error.Code);
    }

    [Fact]
    public void WithASession_ThatSessionIsTheAnswer()
    {
        var user = SeedUser();
        var session = new SessionDto(UserDto(user), Start.AddDays(7));

        var result = new GetCurrentSessionHandler().Handle(session);

        Assert.Same(session, result.Value);
    }

    private static RoomManagement.Application.Users.UserDto UserDto(User user) =>
        RoomManagement.Application.Users.UserDto.From(user);

    /// <summary>Hands out sessions without looking at their expiry or their user, like a query with a bug.</summary>
    private sealed class CarelessSessionRepository(Session session, User user, Session otherSession, User otherUser)
        : ISessionRepository
    {
        public Task<ActiveSession?> FindActiveAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult<ActiveSession?>(
                tokenHash == session.TokenHash ? new ActiveSession(session, user)
                : tokenHash == otherSession.TokenHash ? new ActiveSession(otherSession, otherUser)
                : null);

        public Task<Session?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Add(Session session) => throw new NotSupportedException();

        public void Remove(Session session) => throw new NotSupportedException();

        public Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>Registering, logging in and out, and the protection of a user's card, through the handlers and the real database.</summary>
[Collection(PostgresCollection.Name)]
public class AccountFlowTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private const string Password = "correct horse";

    private Task<Result<StartedSession>> RegisterAsync(
        string email = "jan@example.com", string password = Password, string displayName = "Jan") =>
        Run<RegisterUserHandler, Result<StartedSession>>(h => h.HandleAsync(new RegisterRequest(email, displayName, password), Ct));

    private Task<Result<StartedSession>> LoginAsync(string email = "jan@example.com", string password = Password) =>
        Run<LoginHandler, Result<StartedSession>>(h => h.HandleAsync(new LoginRequest(email, password), Ct));

    private Task<SessionDto?> AuthenticateAsync(string token) =>
        Run<SessionAuthenticator, SessionDto?>(a => a.AuthenticateAsync(token, Ct));

    private Task<Result> LogoutAsync(string token) =>
        Run<LogoutHandler, Result>(h => h.HandleAsync(token, Ct));

    private Task<int> CountAsync<T>(Func<AppDbContext, IQueryable<T>> table) where T : class =>
        InScope(sp => table(sp.GetRequiredService<AppDbContext>()).CountAsync(Ct));

    // ---- registering ----

    [Fact]
    public async Task Registering_StoresTheUser_ThePasswordAndTheSession_Together()
    {
        var result = await RegisterAsync("Jan@Example.com", displayName: "Jan Doe");

        Assert.True(result.IsSuccess);
        var user = await InScope(sp => sp.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(Ct));
        Assert.Equal("jan@example.com", user.Email);
        Assert.Equal("Jan Doe", user.DisplayName);
        Assert.Equal(UserRole.Member, user.Role);
        Assert.Equal(result.Value.Session.User.Id, user.Id);
        Assert.Equal(1, await CountAsync(db => db.UserCredentials));
        Assert.Equal(1, await CountAsync(db => db.Sessions));
    }

    [Fact]
    public async Task ThePasswordInTheDatabase_IsAHash()
    {
        await RegisterAsync();

        var stored = await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .SqlQuery<string>($"SELECT password_hash AS \"Value\" FROM user_credentials").SingleAsync(Ct));

        Assert.StartsWith("pbkdf2-sha256$", stored);
        Assert.DoesNotContain(Password, stored);
    }

    [Fact]
    public async Task TheSecondRegistrationWithTheSameEmail_IsRefused_AndLeavesNothingBehind()
    {
        await RegisterAsync("jan@example.com");

        var again = await RegisterAsync("JAN@example.com", "another password");

        Assert.Equal("user_email_taken", again.Error!.Code);
        Assert.Equal(1, await CountAsync(db => db.Users));
        Assert.Equal(1, await CountAsync(db => db.UserCredentials));
        Assert.Equal(1, await CountAsync(db => db.Sessions));
    }

    [Fact]
    public async Task AnEmailOfAUserWithoutAPassword_CannotBeRegistered()
    {
        await SeedAsync(NewUser("admin@example.com", role: UserRole.Admin));

        var result = await RegisterAsync("admin@example.com");

        Assert.Equal("user_email_taken", result.Error!.Code);
        Assert.Equal(0, await CountAsync(db => db.UserCredentials));
    }

    [Fact]
    public async Task SeveralRegistrationsWithTheSameEmailAtOnce_LetExactlyOneIn_AndStoreNothingOfTheOthers()
    {
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(i =>
            Capture(() => RegisterAsync("jan@example.com", $"password number {i}"))));

        var succeeded = outcomes.OfType<Result<StartedSession>>().Where(r => r.IsSuccess).ToList();
        Assert.Single(succeeded);
        // The others were refused either by the check up front or, when they lost the race, by the unique index.
        Assert.All(outcomes.OfType<Result<StartedSession>>().Where(r => !r.IsSuccess), r => Assert.Equal("user_email_taken", r.Error!.Code));
        Assert.All(outcomes.OfType<Exception>(), e => Assert.Equal("user_email_taken", Assert.IsType<DataConflictException>(e).Code));
        Assert.Equal(1, await CountAsync(db => db.Users));
        Assert.Equal(1, await CountAsync(db => db.UserCredentials));
        Assert.Equal(1, await CountAsync(db => db.Sessions));
    }

    // ---- the session ----

    [Fact]
    public async Task TheTokenOfARegistration_IsRecognized_UntilTheUserLogsOut()
    {
        var registered = await RegisterAsync();
        var token = registered.Value.Token;

        var before = await AuthenticateAsync(token);
        var logout = await LogoutAsync(token);
        var after = await AuthenticateAsync(token);

        Assert.Equal(registered.Value.Session.User.Id, before!.User.Id);
        Assert.True(logout.IsSuccess);
        Assert.Null(after);
        Assert.Equal(0, await CountAsync(db => db.Sessions));
    }

    [Fact]
    public async Task LoggingIn_AfterRegistering_StartsAnotherSession_AndLoggingOutEndsOnlyOne()
    {
        var registered = await RegisterAsync();
        var login = await LoginAsync();

        await LogoutAsync(registered.Value.Token);

        Assert.NotEqual(registered.Value.Token, login.Value.Token);
        Assert.Null(await AuthenticateAsync(registered.Value.Token));
        Assert.NotNull(await AuthenticateAsync(login.Value.Token));
    }

    [Fact]
    public async Task ADeactivatedUser_IsLoggedOutAtOnce_AndCannotLogInAgain()
    {
        var registered = await RegisterAsync();
        await Run<DeactivateUserHandler, Result>(h => h.HandleAsync(registered.Value.Session.User.Id, AsAdmin.UserId, Ct));

        var authenticated = await AuthenticateAsync(registered.Value.Token);
        var login = await LoginAsync();

        Assert.Null(authenticated);
        Assert.Equal("invalid_credentials", login.Error!.Code);
    }

    [Fact]
    public async Task ASessionThatHasExpired_IsNotRecognized_AndIsCleanedUpByTheNextLogin()
    {
        await RegisterAsync();
        var user = await InScope(sp => sp.GetRequiredService<AppDbContext>().Users.AsNoTracking().SingleAsync(Ct));
        var expired = Session.Start(user.Id, DateTimeOffset.UtcNow.AddDays(-30), out var expiredToken);
        await SeedAsync(expired);
        Assert.Equal(2, await CountAsync(db => db.Sessions));

        var recognized = await AuthenticateAsync(expiredToken);
        await LoginAsync();

        Assert.Null(recognized);
        Assert.Equal(2, await CountAsync(db => db.Sessions)); // the registration's, the new one; the expired one is gone
        Assert.Equal(0, await CountAsync(db => db.Sessions.Where(s => s.TokenHash == expired.TokenHash)));
    }

    [Fact]
    public async Task ATokenThatWasMadeUp_IsNotRecognized()
    {
        await RegisterAsync();
        Session.Start(Guid.NewGuid(), DateTimeOffset.UtcNow, out var madeUp);

        Assert.Null(await AuthenticateAsync(madeUp));
    }

    // ---- who may change what belongs to a user ----

    [Fact]
    public async Task ARegisteredUsersCard_CanBeChangedByThemselves_ButNotByAnotherMember()
    {
        var jan = (await RegisterAsync("jan@example.com")).Value.Session.User;
        var anna = (await RegisterAsync("anna@example.com")).Value.Session.User;
        Task<Result> AssignAsync(Actor? actor) =>
            Run<AssignCardHandler, Result>(h => h.HandleAsync(jan.Id, new("04a2245b"), actor, Ct));

        var anonymous = await AssignAsync(null);
        var asAnna = await AssignAsync(new Actor(anna.Id, anna.Role));
        var asJan = await AssignAsync(new Actor(jan.Id, jan.Role));

        Assert.Equal("login_required", anonymous.Error!.Code);
        Assert.Equal("forbidden", asAnna.Error!.Code);
        Assert.True(asJan.IsSuccess);
        var stored = await InScope(sp => sp.GetRequiredService<IUserRepository>().GetByIdAsync(jan.Id, Ct));
        Assert.Equal("04a2245b", stored!.CardId!.Value);
    }

    [Fact]
    public async Task AUserCreatedWithoutAPassword_IsLookedAfterByAnAdmin()
    {
        var legacy = NewUser("legacy@example.com");
        await SeedAsync(legacy);
        Task<Result> AssignAsync(Actor? actor) =>
            Run<AssignCardHandler, Result>(h => h.HandleAsync(legacy.Id, new("04a2245b"), actor, Ct));

        var anonymous = await AssignAsync(null);
        var admin = await AssignAsync(AsAdmin);
        var pin = await Run<SetPinHandler, Result>(h => h.HandleAsync(legacy.Id, new(new string('a', 64)), AsAdmin, Ct));

        Assert.Equal("login_required", anonymous.Error!.Code);
        Assert.True(admin.IsSuccess);
        Assert.True(pin.IsSuccess);
    }

    private static async Task<object?> Capture<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

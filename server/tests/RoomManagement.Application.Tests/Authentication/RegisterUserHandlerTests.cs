using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class RegisterUserHandlerTests : BookingTestBase
{
    private RegisterUserHandler Handler() =>
        new(Users, Credentials, Sessions, Hasher, UnitOfWork, Clock, new RegisterRequestValidator());

    private static RegisterRequest Request(
        string email = "jan@example.com", string displayName = "Jan", string password = "correct horse") =>
        new(email, displayName, password);

    [Fact]
    public async Task ARegistration_CreatesAMember_WhoIsActive_AndStoresItAtOnce()
    {
        var result = await Handler().HandleAsync(Request("Jan@Example.com", " Jan Doe "), Ct);

        Assert.True(result.IsSuccess);
        var user = Assert.Single(Users.Items);
        Assert.Equal("jan@example.com", user.Email);
        Assert.Equal("Jan Doe", user.DisplayName);
        Assert.Equal(UserRole.Member, user.Role);
        Assert.True(user.IsActive);
        Assert.Null(user.CardId);
        Assert.Equal(Clock.UtcNow, user.CreatedAt);
        Assert.Equal(1, UnitOfWork.SaveCount); // the user, the password and the session are saved together
    }

    [Fact]
    public async Task ThePassword_IsStoredOnlyAsAHash()
    {
        await Handler().HandleAsync(Request(password: "correct horse"), Ct);

        var user = Assert.Single(Users.Items);
        var credential = Assert.Single(Credentials.Items);
        Assert.Equal(user.Id, credential.UserId);
        Assert.DoesNotContain("correct horse", credential.PasswordHash);
        Assert.True(Hasher.Verify("correct horse", credential.PasswordHash));
        Assert.Equal(Clock.UtcNow, credential.SetAt);
        Assert.Equal(0, credential.FailedAttempts);
    }

    [Fact]
    public async Task TheNewUser_IsLoggedIn()
    {
        var result = await Handler().HandleAsync(Request(), Ct);

        var user = Assert.Single(Users.Items);
        var session = Assert.Single(Sessions.Items);
        Assert.Equal(user.Id, session.UserId);
        Assert.Equal(Session.HashToken(result.Value.Token), session.TokenHash);
        Assert.Equal(Clock.UtcNow + Session.Lifetime, session.ExpiresAt);
        Assert.Equal(user.Id, result.Value.Session.User.Id);
        Assert.Equal("jan@example.com", result.Value.Session.User.Email);
        Assert.Equal(session.ExpiresAt, result.Value.Session.ExpiresAt);
    }

    [Fact]
    public async Task TheToken_IsNotInTheSessionDto_AndNotStored()
    {
        var result = await Handler().HandleAsync(Request(), Ct);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value.Session);
        Assert.DoesNotContain(result.Value.Token, json);
        Assert.DoesNotContain(result.Value.Token, Assert.Single(Sessions.Items).TokenHash);
        Assert.DoesNotContain(result.Value.Token, result.Value.ToString());
    }

    [Fact]
    public async Task TheUserDto_CarriesNothingSecret()
    {
        var result = await Handler().HandleAsync(Request(password: "correct horse"), Ct);

        var json = System.Text.Json.JsonSerializer.Serialize(result.Value.Session);
        Assert.DoesNotContain("correct horse", json);
        Assert.DoesNotContain("pbkdf2", json);
        Assert.DoesNotContain("assword", json);
    }

    [Fact]
    public async Task AnEmailThatAUserHas_IsTaken_AndNothingIsStored()
    {
        var existing = SeedUser("jan@example.com");
        SeedCredential(existing);
        var users = Users.Items.Count;

        var result = await Handler().HandleAsync(Request("JAN@example.com"), Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("user_email_taken", result.Error.Code);
        Assert.Equal(users, Users.Items.Count);
        Assert.Single(Credentials.Items);
        Assert.Empty(Sessions.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task AnEmailOfAUserWithoutAPassword_IsTakenToo_SoNobodyCanClaimSomeoneElsesAccount()
    {
        SeedUser("admin@example.com"); // created with POST /users, has no password

        var result = await Handler().HandleAsync(Request("admin@example.com"), Ct);

        Assert.Equal("user_email_taken", result.Error!.Code);
        Assert.Empty(Credentials.Items);
        Assert.Empty(Sessions.Items);
    }

    [Fact]
    public async Task AnEmailOfAnInactiveUser_IsTakenToo()
    {
        SeedUser("gone@example.com", active: false);

        var result = await Handler().HandleAsync(Request("gone@example.com"), Ct);

        Assert.Equal("user_email_taken", result.Error!.Code);
    }

    [Theory]
    [InlineData("not-an-email", "Jan", "correct horse", nameof(RegisterRequest.Email))]
    [InlineData("", "Jan", "correct horse", nameof(RegisterRequest.Email))]
    [InlineData("jan@example.com", "", "correct horse", nameof(RegisterRequest.DisplayName))]
    [InlineData("jan@example.com", "Jan", "short", nameof(RegisterRequest.Password))]
    [InlineData("jan@example.com", "Jan", "", nameof(RegisterRequest.Password))]
    public async Task AnInvalidRegistration_ReturnsAValidationError_AndStoresNothing(
        string email, string displayName, string password, string field)
    {
        var result = await Handler().HandleAsync(Request(email, displayName, password), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Contains(field, result.Error.ValidationErrors!.Keys);
        Assert.Empty(Users.Items);
        Assert.Empty(Credentials.Items);
        Assert.Empty(Sessions.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task ExpiredSessionsOfAnyone_AreCleanedUp()
    {
        var other = SeedUser("other@example.com");
        Sessions.Add(Session.Start(other.Id, Start.AddDays(-30), out _));
        var current = Session.Start(other.Id, Start, out _);
        Sessions.Add(current);

        await Handler().HandleAsync(Request(), Ct);

        Assert.Equal(1, Sessions.DeleteExpiredCalls);
        Assert.Contains(current, Sessions.Items); // a session that is still valid stays
        Assert.Equal(2, Sessions.Items.Count); // the current one and the new one
    }

    [Fact]
    public async Task ARefusedRegistration_CleansUpNothing()
    {
        SeedUser("jan@example.com");

        await Handler().HandleAsync(Request(), Ct);

        Assert.Equal(0, Sessions.DeleteExpiredCalls);
    }

    [Fact]
    public async Task WhenAnotherRegistrationWithTheSameEmailWinsTheRace_TheDatabaseRefusesThisOne()
    {
        UnitOfWork.FailWith = new DataConflictException("user_email_taken", "A user with this email already exists.");

        // The API turns this exception into the same 409 as the check up front.
        var exception = await Assert.ThrowsAsync<DataConflictException>(() => Handler().HandleAsync(Request(), Ct));

        Assert.Equal("user_email_taken", exception.Code);
    }
}

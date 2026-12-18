using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Authentication;

public class EnsureAdminHandlerTests : BookingTestBase
{
    private const string Email = "admin@example.com";
    private const string Password = "configured password";

    private Task<Result> RunAsync(string email = Email, string password = Password) =>
        new EnsureAdminHandler(Users, Credentials, Sessions, Hasher, UnitOfWork, Clock, new AdminAccountValidator())
            .HandleAsync(new AdminAccount(email, password), Ct);

    [Fact]
    public async Task OnAnEmptySystem_CreatesTheAdmin_WhoCanLogIn()
    {
        var result = await RunAsync(" Admin@Example.com ");

        Assert.True(result.IsSuccess, result.Error?.Message);
        var admin = Assert.Single(Users.Items);
        Assert.Equal(Email, admin.Email);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.True(Hasher.Verify(Password, Assert.Single(Credentials.Items).PasswordHash));
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task RunAgain_ChangesNothing_AndKeepsTheSessions()
    {
        await RunAsync();
        var admin = Users.Items.Single();
        var hash = Credentials.Items.Single().PasswordHash;
        Sessions.Add(Session.Start(admin.Id, Start, out _));

        await RunAsync();

        Assert.Single(Users.Items);
        Assert.Equal(hash, Assert.Single(Credentials.Items).PasswordHash);
        Assert.Single(Sessions.Items);
    }

    [Fact]
    public async Task AnExistingUserWithoutAPassword_BecomesAnActiveAdmin_AndKeepsTheirName()
    {
        var user = SeedUser(Email, "Anna", active: false);

        await RunAsync();

        Assert.Same(user, Assert.Single(Users.Items));
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.True(user.IsActive);
        Assert.Equal("Anna", user.DisplayName);
        Assert.True(Hasher.Verify(Password, Assert.Single(Credentials.Items).PasswordHash));
    }

    [Fact]
    public async Task SomeoneWhoRegisteredTheAddressFirst_LosesTheirPasswordAndSessions()
    {
        var user = SeedUser(Email);
        var credential = SeedCredential(user, "the squatter's password");
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            credential.RecordAttempt(false, Start);
        var bystander = SeedUser("anna@example.com");
        Sessions.Add(Session.Start(user.Id, Start, out _));
        Sessions.Add(Session.Start(bystander.Id, Start, out _));

        await RunAsync();

        Assert.False(Hasher.Verify("the squatter's password", credential.PasswordHash));
        Assert.True(Hasher.Verify(Password, credential.PasswordHash));
        Assert.False(credential.IsLocked(Start));
        Assert.Equal(bystander.Id, Assert.Single(Sessions.Items).UserId);
    }

    [Theory]
    [InlineData("not an address", Password)]
    [InlineData("", Password)]
    [InlineData(Email, "short")]
    [InlineData(Email, "")]
    public async Task AnInvalidAccount_IsRefused_AndNothingIsStored(string email, string password)
    {
        var result = await RunAsync(email, password);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Empty(Users.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public void TheAccount_DoesNotPrintItsPassword() =>
        Assert.DoesNotContain(Password, new AdminAccount(Email, Password).ToString());
}

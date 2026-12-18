using FluentValidation.Results;
using RoomManagement.Application.Authentication;

namespace RoomManagement.Application.Tests.Authentication;

public class SessionValidatorTests
{
    private static readonly RegisterRequestValidator Register = new();
    private static readonly LoginRequestValidator Login = new();

    private static RegisterRequest ValidRegistration => new("jan@example.com", "Jan", "correct horse");

    private static IEnumerable<string> FieldsWithErrors(ValidationResult result) =>
        result.Errors.Select(e => e.PropertyName).Distinct();

    // ---- registering ----

    [Fact]
    public void AValidRegistration_Passes()
    {
        Assert.True(Register.Validate(ValidRegistration).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("jan")]
    [InlineData("jan@")]
    [InlineData("@example.com")]
    [InlineData("jan@example")]
    [InlineData("jan@@example.com")]
    [InlineData("jan doe@example.com")]
    public void AnEmailThatIsNotOne_IsRefused(string email)
    {
        var result = Register.Validate(ValidRegistration with { Email = email });

        Assert.Equal([nameof(RegisterRequest.Email)], FieldsWithErrors(result));
    }

    [Fact]
    public void AnEmailThatIsTooLong_IsRefused()
    {
        var email = new string('a', 250) + "@example.com";

        Assert.Equal([nameof(RegisterRequest.Email)], FieldsWithErrors(Register.Validate(ValidRegistration with { Email = email })));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptyDisplayName_IsRefused(string displayName)
    {
        var result = Register.Validate(ValidRegistration with { DisplayName = displayName });

        Assert.Equal([nameof(RegisterRequest.DisplayName)], FieldsWithErrors(result));
    }

    [Fact]
    public void ADisplayNameThatIsTooLong_IsRefused()
    {
        var result = Register.Validate(ValidRegistration with { DisplayName = new string('x', 101) });

        Assert.Equal([nameof(RegisterRequest.DisplayName)], FieldsWithErrors(result));
        Assert.True(Register.Validate(ValidRegistration with { DisplayName = new string('x', 100) }).IsValid);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(20)]
    [InlineData(128)]
    public void APasswordOfAcceptableLength_Passes(int length)
    {
        Assert.True(Register.Validate(ValidRegistration with { Password = new string('x', length) }).IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(129)]
    [InlineData(5000)]
    public void APasswordThatIsTooShortOrTooLong_IsRefused(int length)
    {
        var result = Register.Validate(ValidRegistration with { Password = new string('x', length) });

        Assert.Equal([nameof(RegisterRequest.Password)], FieldsWithErrors(result));
    }

    [Fact]
    public void APasswordOfOnlySpaces_IsRefused()
    {
        var result = Register.Validate(ValidRegistration with { Password = "          " });

        Assert.Equal([nameof(RegisterRequest.Password)], FieldsWithErrors(result));
    }

    [Fact]
    public void APasswordWithSpacesInIt_IsFine_AndItsLengthCountsThem()
    {
        Assert.True(Register.Validate(ValidRegistration with { Password = "a b c d e" }).IsValid);
    }

    [Fact]
    public void TheMessagesDoNotRepeatThePassword()
    {
        var result = Register.Validate(ValidRegistration with { Password = "secret1" });

        Assert.All(result.Errors, e => Assert.DoesNotContain("secret1", e.ErrorMessage));
    }

    // ---- logging in ----

    [Fact]
    public void ALogin_NeedsOnlyThatSomethingWasSent()
    {
        Assert.True(Login.Validate(new LoginRequest("jan@example.com", "x")).IsValid);
        Assert.True(Login.Validate(new LoginRequest("not an email", "x")).IsValid); // a wrong email is a wrong login, not a bad request
    }

    [Theory]
    [InlineData("", "x", nameof(LoginRequest.Email))]
    [InlineData("   ", "x", nameof(LoginRequest.Email))]
    [InlineData("jan@example.com", "", nameof(LoginRequest.Password))]
    [InlineData("jan@example.com", "   ", nameof(LoginRequest.Password))]
    public void ALoginWithoutAnEmailOrPassword_IsRefused(string email, string password, string field)
    {
        var result = Login.Validate(new LoginRequest(email, password));

        Assert.Equal([field], FieldsWithErrors(result));
    }

    [Fact]
    public void ALoginWithAnAbsurdlyLongPassword_IsRefusedBeforeAnythingIsHashed()
    {
        var result = Login.Validate(new LoginRequest("jan@example.com", new string('x', 129)));

        Assert.Equal([nameof(LoginRequest.Password)], FieldsWithErrors(result));
        Assert.True(Login.Validate(new LoginRequest("jan@example.com", new string('x', 128))).IsValid);
    }

    [Fact]
    public void ALoginWithAnEmailThatIsTooLong_IsRefused()
    {
        var result = Login.Validate(new LoginRequest(new string('a', 255), "x"));

        Assert.Equal([nameof(LoginRequest.Email)], FieldsWithErrors(result));
    }

    // ---- logs ----

    [Fact]
    public void TheRequests_DoNotPrintThePassword()
    {
        var registration = ValidRegistration.ToString();
        var login = new LoginRequest("jan@example.com", "correct horse").ToString();

        Assert.DoesNotContain("correct horse", registration);
        Assert.DoesNotContain("correct horse", login);
        Assert.Contains("jan@example.com", registration);
        Assert.Contains("jan@example.com", login);
    }
}

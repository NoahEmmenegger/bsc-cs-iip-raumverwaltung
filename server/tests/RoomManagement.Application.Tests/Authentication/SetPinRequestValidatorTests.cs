using RoomManagement.Application.Authentication;

namespace RoomManagement.Application.Tests.Authentication;

public class SetPinRequestValidatorTests
{
    private readonly SetPinRequestValidator _validator = new();

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    public void ASha256Hash_IsValid(string pinHash)
    {
        Assert.True(_validator.Validate(new SetPinRequest(pinHash)).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself instead of its hash
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")] // 65 characters
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void AnythingElse_IsReported(string? pinHash)
    {
        var result = _validator.Validate(new SetPinRequest(pinHash!));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(SetPinRequest.PinHash), error.PropertyName);
        Assert.Contains("64 hexadecimal characters", error.ErrorMessage);
    }
}

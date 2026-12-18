using RoomManagement.Application.Authentication;

namespace RoomManagement.Application.Tests.Authentication;

public class NfcAuthRequestValidatorTests
{
    private readonly NfcAuthRequestValidator _validator = new();

    [Fact]
    public void ValidRequest_IsValid()
    {
        Assert.True(_validator.Validate(new NfcAuthRequest("012345", Guid.NewGuid())).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData(" 12345")]
    [InlineData("12345a")]
    [InlineData("١٢٣٤٥٦")]
    [InlineData(null)]
    public void MalformedCode_IsInvalid(string? code)
    {
        var result = _validator.Validate(new NfcAuthRequest(code!, Guid.NewGuid()));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(NfcAuthRequest.Code), error.PropertyName);
    }

    [Fact]
    public void EmptyUserId_IsInvalid()
    {
        var result = _validator.Validate(new NfcAuthRequest("123456", Guid.Empty));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(NfcAuthRequest.UserId), error.PropertyName);
    }
}

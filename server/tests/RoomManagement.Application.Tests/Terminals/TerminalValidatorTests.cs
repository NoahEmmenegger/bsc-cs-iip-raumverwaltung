using RoomManagement.Application.Terminals;

namespace RoomManagement.Application.Tests.Terminals;

public class TerminalValidatorTests
{
    private static readonly string Hash = TestPin.Hash("04a2245b", "1234");

    private readonly PinAuthRequestValidator _pinAuth = new();
    private readonly CheckInRequestValidator _checkIn = new();
    private readonly CheckOutRequestValidator _checkOut = new();

    // ---- PIN entry ----

    [Fact]
    public void PinAuth_ACardAndAHash_IsValid()
    {
        Assert.True(_pinAuth.Validate(new PinAuthRequest("04a2245b", Hash)).IsValid);
        Assert.True(_pinAuth.Validate(new PinAuthRequest(" 04A2245B ", Hash.ToUpperInvariant())).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("04:a2:24:5b")]
    public void PinAuth_AMissingOrMalformedCardId_IsReportedWithTheDomainMessage(string? cardId)
    {
        var result = _pinAuth.Validate(new PinAuthRequest(cardId!, Hash));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(PinAuthRequest.CardId), error.PropertyName);
        Assert.StartsWith("Card id", error.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself
    [InlineData("0123456789abcdef")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void PinAuth_AMissingOrMalformedHash_IsReported(string? pinHash)
    {
        var result = _pinAuth.Validate(new PinAuthRequest("04a2245b", pinHash!));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(PinAuthRequest.PinHash), error.PropertyName);
        Assert.Contains("SHA-256", error.ErrorMessage);
    }

    // ---- check-in ----

    [Fact]
    public void CheckIn_AUser_IsValid_WithOrWithoutABooking()
    {
        Assert.True(_checkIn.Validate(new CheckInRequest(Guid.NewGuid())).IsValid);
        Assert.True(_checkIn.Validate(new CheckInRequest(Guid.NewGuid(), Guid.NewGuid())).IsValid);
    }

    [Fact]
    public void CheckIn_AnEmptyUserId_IsReported()
    {
        var result = _checkIn.Validate(new CheckInRequest(Guid.Empty));

        Assert.Equal(nameof(CheckInRequest.UserId), Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void CheckIn_AnEmptyBookingId_IsReported_ButNoBookingIsFine()
    {
        var result = _checkIn.Validate(new CheckInRequest(Guid.NewGuid(), Guid.Empty));

        Assert.Equal(nameof(CheckInRequest.BookingId), Assert.Single(result.Errors).PropertyName);
    }

    // ---- check-out ----

    [Fact]
    public void CheckOut_AUser_IsValid()
    {
        Assert.True(_checkOut.Validate(new CheckOutRequest(Guid.NewGuid())).IsValid);
    }

    [Fact]
    public void CheckOut_AnEmptyUserId_IsReported()
    {
        var result = _checkOut.Validate(new CheckOutRequest(Guid.Empty));

        Assert.Equal(nameof(CheckOutRequest.UserId), Assert.Single(result.Errors).PropertyName);
    }
}

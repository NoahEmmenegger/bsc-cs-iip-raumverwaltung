using RoomManagement.Application.Scans;

namespace RoomManagement.Application.Tests.Scans;

public class CardScanRequestValidatorTests
{
    private readonly CardScanRequestValidator _validator = new();

    [Theory]
    [InlineData("04a2245b")]
    [InlineData(" 04A2245B ")]
    [InlineData("card-1_x")]
    public void WellFormedCardId_IsValid(string cardId)
    {
        Assert.True(_validator.Validate(new CardScanRequest(cardId)).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("04:a2:24:5b")]
    public void MissingOrMalformedCardId_IsReportedWithTheDomainMessage(string? cardId)
    {
        var result = _validator.Validate(new CardScanRequest(cardId!));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(CardScanRequest.CardId), error.PropertyName);
        Assert.StartsWith("Card id", error.ErrorMessage);
    }
}

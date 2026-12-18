using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Billing;

public class SwissPaymentsTests
{
    // The example accounts of the Swiss payment standards.
    private const string Iban = "CH9300762011623852957";
    private const string QrIban = "CH4431999123000889012";

    [Theory]
    [InlineData(Iban)]
    [InlineData("ch93 0076 2011 6238 5295 7")]
    [InlineData(QrIban)]
    [InlineData("LI21088100002324013AA")]
    public void IsValidSwissIban_ValidIbans_AreAccepted(string iban) =>
        Assert.True(SwissPayments.IsValidSwissIban(iban));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("CH9300762011623852958")] // wrong check digits
    [InlineData("CH93007620116238529")] // too short
    [InlineData("DE89370400440532013000")] // not Swiss
    [InlineData("CHXX00762011623852957")]
    public void IsValidSwissIban_Others_AreRefused(string? iban) =>
        Assert.False(SwissPayments.IsValidSwissIban(iban));

    [Fact]
    public void NormalizeIban_RemovesSpacesAndUpperCases() =>
        Assert.Equal(Iban, SwissPayments.NormalizeIban(" ch93 0076 2011 6238 5295 7 "));

    [Fact]
    public void FormatIban_GroupsByFour() =>
        Assert.Equal("CH93 0076 2011 6238 5295 7", SwissPayments.FormatIban(Iban));

    [Fact]
    public void IsQrIban_OnlyForInstitutionIdentifiers30000To31999()
    {
        Assert.True(SwissPayments.IsQrIban(QrIban));
        Assert.False(SwissPayments.IsQrIban(Iban));
        Assert.False(SwissPayments.IsQrIban("not an iban"));
    }

    [Fact]
    public void QrReference_AddsTheCheckDigit_ByTheExampleOfTheGuidelines() =>
        Assert.Equal("210000000003139471430009017", SwissPayments.QrReference("21000000000313947143000901"));

    [Fact]
    public void QrReference_PadsWithZerosAtTheFront()
    {
        var reference = SwissPayments.QrReference("202600012");

        Assert.Equal(27, reference.Length);
        Assert.StartsWith("00000000000000000202600012", reference);
        Assert.All(reference, c => Assert.True(char.IsAsciiDigit(c)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12a")]
    [InlineData("123456789012345678901234567")] // 27 digits
    public void QrReference_NotUpTo26Digits_Throws(string reference) =>
        Assert.Throws<DomainException>(() => SwissPayments.QrReference(reference));

    [Fact]
    public void FormatQrReference_TwoDigitsThenGroupsOfFive() =>
        Assert.Equal("21 00000 00003 13947 14300 09017", SwissPayments.FormatQrReference("210000000003139471430009017"));

    [Fact]
    public void CreditorReference_AddsTheCheckDigits_ByTheExampleOfIso11649() =>
        Assert.Equal("RF18539007547034", SwissPayments.CreditorReference("539007547034"));

    [Fact]
    public void CreditorReference_AcceptsLetters() =>
        Assert.StartsWith("RF", SwissPayments.CreditorReference("AB12"));

    [Theory]
    [InlineData("")]
    [InlineData("a-b")]
    [InlineData("1234567890123456789012")] // 22 characters
    public void CreditorReference_Invalid_Throws(string reference) =>
        Assert.Throws<DomainException>(() => SwissPayments.CreditorReference(reference));

    [Fact]
    public void FormatCreditorReference_GroupsByFour() =>
        Assert.Equal("RF18 5390 0754 7034", SwissPayments.FormatCreditorReference("RF18539007547034"));
}

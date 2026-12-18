using RoomManagement.Application.Billing;

namespace RoomManagement.Application.Tests.Billing;

public class BillingSettingsTests
{
    [Fact]
    public void TheDefaults_AreValid_AndMarkedAsExample()
    {
        var settings = new BillingSettings();

        settings.Validate();

        Assert.True(settings.IsExample);
        Assert.Equal(30, settings.PaymentTermDays);
        Assert.Equal(0m, settings.VatRate);
    }

    [Fact]
    public void ARealIban_IsNormalized_AndNoLongerAnExample()
    {
        var settings = new BillingSettings { Iban = "ch44 3199 9123 0008 8901 2" };

        settings.Validate();

        Assert.Equal("CH4431999123000889012", settings.Iban);
        Assert.False(settings.IsExample);
    }

    [Fact]
    public void AnInvalidIban_NamesTheSetting()
    {
        var settings = new BillingSettings { Iban = "CH0000000000000000000" };

        var exception = Assert.Throws<InvalidOperationException>(settings.Validate);

        Assert.Contains("Billing:Iban", exception.Message);
    }

    [Theory]
    [InlineData("CreditorName")]
    [InlineData("CreditorStreet")]
    [InlineData("CreditorBuildingNumber")]
    [InlineData("CreditorPostalCode")]
    [InlineData("CreditorTown")]
    public void AnEmptyCreditorField_NamesTheSetting(string field)
    {
        var settings = new BillingSettings();
        typeof(BillingSettings).GetProperty(field)!.SetValue(settings, " ");

        var exception = Assert.Throws<InvalidOperationException>(settings.Validate);

        Assert.Contains($"Billing:{field}", exception.Message);
    }

    [Fact]
    public void ACountryOtherThanChOrLi_IsRefused() =>
        Assert.Throws<InvalidOperationException>(new BillingSettings { CreditorCountry = "DE" }.Validate);

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void AVatRateOutOfRange_IsRefused(int rate) =>
        Assert.Throws<InvalidOperationException>(new BillingSettings { VatRate = rate }.Validate);

    [Theory]
    [InlineData(-1)]
    [InlineData(366)]
    public void APaymentTermOutOfRange_IsRefused(int days) =>
        Assert.Throws<InvalidOperationException>(new BillingSettings { PaymentTermDays = days }.Validate);
}

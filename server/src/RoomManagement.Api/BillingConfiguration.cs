using RoomManagement.Application.Billing;

namespace RoomManagement.Api;

internal static class BillingConfiguration
{
    /// <summary>
    /// Reads <c>Billing</c> from the configuration. A setting that is missing or blank keeps its default, so that an
    /// environment variable which is passed on empty (as docker compose does) changes nothing.
    /// </summary>
    public static BillingSettings Read(IConfiguration configuration)
    {
        var section = configuration.GetSection("Billing");
        var settings = new BillingSettings();

        string Text(string key, string fallback) => section[key] is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
        string? Optional(string key) => section[key] is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

        settings.CreditorName = Text("CreditorName", settings.CreditorName);
        settings.CreditorStreet = Text("CreditorStreet", settings.CreditorStreet);
        settings.CreditorBuildingNumber = Text("CreditorBuildingNumber", settings.CreditorBuildingNumber);
        settings.CreditorPostalCode = Text("CreditorPostalCode", settings.CreditorPostalCode);
        settings.CreditorTown = Text("CreditorTown", settings.CreditorTown);
        settings.CreditorCountry = Text("CreditorCountry", settings.CreditorCountry).ToUpperInvariant();
        settings.Iban = Text("Iban", settings.Iban);
        settings.Uid = Optional("Uid");
        settings.VatNumber = Optional("VatNumber");

        if (Optional("VatRate") is { } vatRate)
            settings.VatRate = decimal.TryParse(vatRate, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new InvalidOperationException("The setting Billing:VatRate is not a number.");
        if (Optional("PaymentTermDays") is { } days)
            settings.PaymentTermDays = int.TryParse(days, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsedDays)
                ? parsedDays
                : throw new InvalidOperationException("The setting Billing:PaymentTermDays is not a number.");

        return settings;
    }
}

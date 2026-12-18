using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Billing;

/// <summary>
/// Who issues the invoices and how they are paid (<c>Billing</c> in the configuration). The defaults are an example
/// creditor with the example IBAN of the Swiss payment standards, so that the application runs without any setup;
/// <see cref="IsExample"/> tells whether the real data was not set yet.
/// </summary>
public sealed class BillingSettings
{
    public const string ExampleIban = "CH9300762011623852957";

    public string CreditorName { get; set; } = "Muster Raumvermietung";
    public string CreditorStreet { get; set; } = "Musterstrasse";
    public string CreditorBuildingNumber { get; set; } = "1";
    public string CreditorPostalCode { get; set; } = "6343";
    public string CreditorTown { get; set; } = "Rotkreuz";

    /// <summary>Two letter country code; the QR bill allows only CH and LI.</summary>
    public string CreditorCountry { get; set; } = "CH";

    /// <summary>The account that is paid into. With a QR-IBAN the invoice gets a QR reference, otherwise an ISO 11649 reference.</summary>
    public string Iban { get; set; } = ExampleIban;

    /// <summary>The company identification number, such as <c>CHE-123.456.789</c>; printed on the invoice if set.</summary>
    public string? Uid { get; set; }

    /// <summary>The VAT number, such as <c>CHE-123.456.789 MWST</c>; printed on the invoice if set. Needed for an issuer that is liable to VAT.</summary>
    public string? VatNumber { get; set; }

    /// <summary>The VAT rate in percent that the room rates include; 0 if no VAT is charged.</summary>
    public decimal VatRate { get; set; }

    /// <summary>Days after the invoice date until the invoice is due.</summary>
    public int PaymentTermDays { get; set; } = 30;

    public bool IsExample => SwissPayments.NormalizeIban(Iban) == ExampleIban;

    /// <summary>Checks the settings; the message names the setting that is wrong.</summary>
    /// <exception cref="InvalidOperationException">A setting is missing or not valid.</exception>
    public void Validate()
    {
        Require(CreditorName, nameof(CreditorName), 70);
        Require(CreditorStreet, nameof(CreditorStreet), 70);
        Require(CreditorBuildingNumber, nameof(CreditorBuildingNumber), 16);
        Require(CreditorPostalCode, nameof(CreditorPostalCode), 16);
        Require(CreditorTown, nameof(CreditorTown), 35);

        if (CreditorCountry is not ("CH" or "LI"))
            throw Invalid(nameof(CreditorCountry), "must be CH or LI");
        if (!SwissPayments.IsValidSwissIban(Iban))
            throw Invalid(nameof(Iban), "is not a valid Swiss or Liechtenstein IBAN");
        if (VatRate is < 0 or > 100)
            throw Invalid(nameof(VatRate), "must be between 0 and 100");
        if (PaymentTermDays is < 0 or > 365)
            throw Invalid(nameof(PaymentTermDays), "must be between 0 and 365");

        Iban = SwissPayments.NormalizeIban(Iban);
    }

    private static void Require(string? value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw Invalid(name, "must not be empty");
        if (value.Length > maxLength)
            throw Invalid(name, $"must not be longer than {maxLength} characters");
    }

    private static InvalidOperationException Invalid(string name, string problem) =>
        new($"The setting Billing:{name} {problem}.");
}

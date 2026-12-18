using System.Globalization;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Infrastructure.Billing;

/// <summary>The content of a Swiss QR code (Swiss Implementation Guidelines QR-bill, version 2.x) for an invoice.</summary>
public static class SwissQrPayload
{
    /// <summary>The kind of reference an invoice gets for the account: QRR for a QR-IBAN, otherwise SCOR.</summary>
    public static (string Type, string Reference) ReferenceFor(BillingSettings settings, Invoice invoice)
    {
        var digits = new string(invoice.Number.Where(char.IsAsciiDigit).ToArray());

        return SwissPayments.IsQrIban(settings.Iban)
            ? ("QRR", SwissPayments.QrReference(digits))
            : ("SCOR", SwissPayments.CreditorReference(digits));
    }

    public static string AdditionalInformation(Invoice invoice) => $"Rechnung {invoice.Number}";

    /// <summary>The text that the QR code stands for; the debtor is left open, the payer enters it.</summary>
    public static string Build(BillingSettings settings, Invoice invoice)
    {
        var (referenceType, reference) = ReferenceFor(settings, invoice);

        string[] lines =
        [
            "SPC", "0200", "1",
            SwissPayments.NormalizeIban(settings.Iban),
            // Creditor: structured address.
            "S", settings.CreditorName, settings.CreditorStreet, settings.CreditorBuildingNumber,
            settings.CreditorPostalCode, settings.CreditorTown, settings.CreditorCountry,
            // Ultimate creditor: not used, seven empty elements.
            "", "", "", "", "", "", "",
            invoice.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            invoice.Currency,
            // Debtor: left empty.
            "", "", "", "", "", "", "",
            referenceType, reference, AdditionalInformation(invoice),
            "EPD",
        ];

        return string.Join("\n", lines);
    }
}

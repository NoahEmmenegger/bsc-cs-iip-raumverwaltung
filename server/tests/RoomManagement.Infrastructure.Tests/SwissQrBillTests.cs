using System.Text;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Infrastructure.Billing;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>The QR code content and the PDF of an invoice, without a database.</summary>
public class SwissQrBillTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private const string QrIban = "CH4431999123000889012";

    private static Invoice NewInvoice(decimal hourlyRate = 30m, decimal vatRate = 0m, long sequence = 12)
    {
        var booking = Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, Start.AddHours(1));
        booking.CheckIn(Start);
        return Invoice.Issue(booking, hourlyRate, Start.AddHours(2), sequence, vatRate);
    }

    private static InvoiceDocument Document(Invoice invoice) =>
        new(invoice, "Raum Süd", "Campus Rotkreuz", "Jan Müller", "jan@example.com");

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    // ---- payload ----

    [Fact]
    public void Payload_FollowsTheLayoutOfTheSwissImplementationGuidelines()
    {
        var lines = SwissQrPayload.Build(new BillingSettings(), NewInvoice()).Split('\n');

        Assert.Equal(31, lines.Length);
        Assert.Equal(["SPC", "0200", "1"], lines[..3]);
        Assert.Equal("CH9300762011623852957", lines[3]);
        Assert.Equal(["S", "Muster Raumvermietung", "Musterstrasse", "1", "6343", "Rotkreuz", "CH"], lines[4..11]);
        Assert.All(lines[11..18], line => Assert.Equal("", line)); // ultimate creditor
        Assert.Equal("30.00", lines[18]);
        Assert.Equal("CHF", lines[19]);
        Assert.All(lines[20..27], line => Assert.Equal("", line)); // debtor
        Assert.Equal("Rechnung 2026-00012", lines[29]);
        Assert.Equal("EPD", lines[30]);
    }

    [Fact]
    public void Payload_WithAnOrdinaryIban_HasACreditorReference()
    {
        var lines = SwissQrPayload.Build(new BillingSettings(), NewInvoice()).Split('\n');

        Assert.Equal("SCOR", lines[27]);
        Assert.Equal(SwissPayments.CreditorReference("202600012"), lines[28]);
    }

    [Fact]
    public void Payload_WithAQrIban_HasAQrReference()
    {
        var lines = SwissQrPayload.Build(new BillingSettings { Iban = QrIban }, NewInvoice()).Split('\n');

        Assert.Equal(QrIban, lines[3]);
        Assert.Equal("QRR", lines[27]);
        Assert.Equal(SwissPayments.QrReference("202600012"), lines[28]);
        Assert.Equal(27, lines[28].Length);
    }

    [Fact]
    public void Payload_AmountHasTwoDecimalsAndNoSeparators()
    {
        var invoice = NewInvoice(hourlyRate: 1234.5m);

        Assert.Equal("1234.50", SwissQrPayload.Build(new BillingSettings(), invoice).Split('\n')[18]);
    }

    // ---- pdf ----

    [Fact]
    public void Pdf_OfAnOpenInvoice_HasTheInvoiceAndThePaymentSlip()
    {
        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(NewInvoice())));

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains("Rechnung Nr. 2026-00012", text);
        Assert.Contains("Muster Raumvermietung", text);
        Assert.Contains("Jan Müller", text);
        Assert.Contains("Raumnutzung Raum Süd, Campus Rotkreuz", text);
        Assert.Contains("Empfangsschein", text);
        Assert.Contains("Zahlteil", text);
        Assert.Contains("Annahmestelle", text);
        Assert.Contains("CH93 0076 2011 6238 5295 7", text);
        Assert.Contains("RF", text);
        Assert.Contains("Rechnung 2026-00012", text);
        Assert.Contains("(30.00)", text);
    }

    [Fact]
    public void Pdf_WithAQrIban_ShowsTheQrReferenceInBlocks()
    {
        var settings = new BillingSettings { Iban = QrIban };
        var invoice = NewInvoice();

        var text = Text(new SimpleInvoicePdfRenderer(settings).Render(Document(invoice)));

        Assert.Contains(SwissPayments.FormatQrReference(SwissPayments.QrReference("202600012")), text);
        Assert.Contains("CH44 3199 9123 0008 8901 2", text);
    }

    [Fact]
    public void Pdf_DrawsTheQrCodeAsFilledRectangles()
    {
        var plain = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(NewInvoice())));

        var rectangles = plain.Split(" re").Length - 1;

        Assert.True(rectangles > 300, $"Expected the modules of a QR code, found {rectangles} rectangles.");
    }

    [Fact]
    public void Pdf_WithVat_ShowsNetAndTax()
    {
        var invoice = NewInvoice(hourlyRate: 108.10m, vatRate: 8.1m);

        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings { VatRate = 8.1m, VatNumber = "CHE-123.456.789 MWST", Uid = "CHE-123.456.789" })
            .Render(Document(invoice)));

        Assert.Contains("MWST 8.1 %", text);
        Assert.Contains("(8.10)", text);
        Assert.Contains("(100.00)", text);
        Assert.Contains("(108.10)", text);
        Assert.Contains("MWST-Nr.: CHE-123.456.789 MWST", text);
        Assert.Contains("UID: CHE-123.456.789", text);
        Assert.Contains("enthalten 8.1 % Mehrwertsteuer", text);
    }

    [Fact]
    public void Pdf_WithoutVat_SaysSo()
    {
        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(NewInvoice())));

        Assert.Contains("keine Mehrwertsteuer ausgewiesen", text);
        Assert.DoesNotContain("Nettobetrag", text);
    }

    [Fact]
    public void Pdf_OfAPaidInvoice_HasNoPaymentSlip()
    {
        var invoice = NewInvoice();
        invoice.MarkPaid(Start.AddDays(3));

        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(invoice)));

        Assert.Contains("bezahlt", text);
        Assert.Contains("Die Rechnung ist bezahlt", text);
        Assert.DoesNotContain("Zahlteil", text);
        Assert.DoesNotContain("Empfangsschein", text);
    }

    [Fact]
    public void Pdf_OfACancelledInvoice_HasNoPaymentSlip()
    {
        var invoice = NewInvoice();
        invoice.Cancel();

        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(invoice)));

        Assert.Contains("storniert", text);
        Assert.DoesNotContain("Zahlteil", text);
    }

    [Fact]
    public void Pdf_ShowsTheDueDate()
    {
        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(Document(NewInvoice())));

        // Issued on 2 November 2026, due after 30 days.
        Assert.Contains("(02.11.2026)", text);
        Assert.Contains("(02.12.2026)", text);
    }

    [Fact]
    public void Pdf_EscapesParenthesesInNames()
    {
        var document = new InvoiceDocument(NewInvoice(), "Raum (Süd)", "", "Jan (J.) Müller", "jan@example.com");

        var text = Text(new SimpleInvoicePdfRenderer(new BillingSettings()).Render(document));

        Assert.Contains("Jan \\(J.\\) Müller", text);
    }
}

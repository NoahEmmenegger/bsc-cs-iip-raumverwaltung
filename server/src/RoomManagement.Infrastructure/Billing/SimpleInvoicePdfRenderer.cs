using System.Globalization;
using Net.Codecrete.QrCodeGenerator;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Infrastructure.Billing;

/// <summary>
/// Draws an invoice as a one-page A4 PDF: the invoice itself on top and, while it is open, the payment slip of the Swiss
/// QR bill at the bottom (receipt and payment part with the QR code, as the Swiss Implementation Guidelines lay them
/// out). The standard fonts are used, so no font is embedded and no PDF library is needed.
/// </summary>
public sealed class SimpleInvoicePdfRenderer(BillingSettings settings, TimeZoneInfo? timeZone = null) : IInvoicePdfRenderer
{
    private const double Left = 50;
    private const double Right = 545;

    // The payment slip is 210 x 105 mm and sits at the bottom of the page; its y axis here points down from its top edge.
    private const double SlipHeight = 105;

    private readonly TimeZoneInfo _zone = timeZone ?? FindDefaultZone();

    public byte[] Render(InvoiceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var invoice = document.Invoice;
        var page = new PdfPage();

        DrawInvoice(page, document);
        if (invoice.Status == PaymentStatus.Open)
            DrawPaymentSlip(page, invoice);

        return page.ToPdf();
    }

    // ---- the invoice ----

    private void DrawInvoice(PdfPage page, InvoiceDocument document)
    {
        var invoice = document.Invoice;

        // Issuer.
        page.Text(Left, 790, settings.CreditorName, bold: true, size: 12);
        page.Text(Left, 776, $"{settings.CreditorStreet} {settings.CreditorBuildingNumber}", size: 9);
        page.Text(Left, 765, $"{settings.CreditorCountry}-{settings.CreditorPostalCode} {settings.CreditorTown}", size: 9);
        var y = 754.0;
        if (!string.IsNullOrWhiteSpace(settings.Uid))
        {
            page.Text(Left, y, $"UID: {settings.Uid}", size: 9);
            y -= 11;
        }

        if (!string.IsNullOrWhiteSpace(settings.VatNumber))
            page.Text(Left, y, $"MWST-Nr.: {settings.VatNumber}", size: 9);

        // Customer.
        page.Text(340, 725, document.CustomerName, size: 12);
        page.Text(340, 710, document.CustomerEmail, size: 10);

        page.Text(Left, 660, $"Rechnung Nr. {invoice.Number}", bold: true, size: 18);

        // Data of the invoice.
        var meta = new List<(string Label, string Value)>
        {
            ("Rechnungsdatum", Date(invoice.IssuedAt)),
            ("Leistungsdatum", Date(invoice.PeriodStart)),
            ("Zahlbar bis", Date(invoice.DueAt)),
            ("Zahlungsstatus", StatusText(invoice.Status)),
        };
        if (invoice.PaidAt is { } paidAt)
            meta.Add(("Bezahlt am", Date(paidAt)));

        var metaY = 635.0;
        foreach (var (label, value) in meta)
        {
            page.Text(Left, metaY, label, bold: true, size: 10);
            page.Text(170, metaY, value, size: 10);
            metaY -= 14;
        }

        // Table.
        const double headerY = 560;
        page.Line(Left, headerY + 16, Right, headerY + 16);
        page.Text(Left, headerY, "Beschreibung", bold: true, size: 10);
        page.Text(330, headerY, "Minuten", bold: true, size: 10);
        page.Text(390, headerY, "Preis/Std.", bold: true, size: 10);
        page.Text(480, headerY, "Betrag", bold: true, size: 10);
        page.Line(Left, headerY - 6, Right, headerY - 6);

        const double rowY = 540;
        var room = string.IsNullOrWhiteSpace(document.Building) ? document.RoomName : $"{document.RoomName}, {document.Building}";
        page.Text(Left, rowY, $"Raumnutzung {room}", size: 10);
        page.Text(Left, rowY - 13, $"{DateTimeText(invoice.PeriodStart)} bis {TimeText(invoice.PeriodEnd)} Uhr", size: 9);
        page.Text(330, rowY, invoice.BilledMinutes.ToString(CultureInfo.InvariantCulture), size: 10);
        page.Text(390, rowY, Money(invoice.HourlyRate), size: 10);
        page.Text(480, rowY, Money(invoice.Amount), size: 10);

        var totalsY = rowY - 32;
        page.Line(Left, totalsY + 12, Right, totalsY + 12);
        if (invoice.VatRate > 0)
        {
            page.Text(330, totalsY, $"Nettobetrag {invoice.Currency}", size: 10);
            page.Text(480, totalsY, Money(invoice.NetAmount), size: 10);
            totalsY -= 14;
            page.Text(330, totalsY, $"MWST {Rate(invoice.VatRate)} %", size: 10);
            page.Text(480, totalsY, Money(invoice.VatAmount), size: 10);
            totalsY -= 18;
        }

        page.Text(330, totalsY, $"Total {invoice.Currency}", bold: true, size: 12);
        page.Text(480, totalsY, Money(invoice.Amount), bold: true, size: 12);

        var notesY = totalsY - 40;
        page.Text(Left, notesY, invoice.VatRate > 0
            ? $"Die Preise enthalten {Rate(invoice.VatRate)} % Mehrwertsteuer."
            : "Es wird keine Mehrwertsteuer ausgewiesen.", size: 9);
        page.Text(Left, notesY - 12, "Abgerechnet wird jede begonnene Minute der tatsächlichen Nutzung.", size: 9);
        page.Text(Left, notesY - 24, "Bei vorzeitigem Check-out endet die Nutzung mit dem Check-out.", size: 9);

        switch (invoice.Status)
        {
            case PaymentStatus.Open:
                page.Text(Left, notesY - 36, $"Bitte bezahlen Sie bis {Date(invoice.DueAt)} mit dem Zahlteil unten.", size: 9);
                break;
            case PaymentStatus.Paid:
                page.Text(Left, notesY - 36, "Die Rechnung ist bezahlt. Vielen Dank.", size: 9);
                break;
            case PaymentStatus.Cancelled:
                page.Text(Left, notesY - 36, "Diese Rechnung wurde storniert. Es wird nichts geschuldet.", bold: true, size: 9);
                break;
        }
    }

    // ---- the payment slip of the QR bill ----

    private static double X(double millimetres) => PdfPage.Mm(millimetres);

    private static double Y(double millimetresFromSlipTop) => PdfPage.Mm(SlipHeight - millimetresFromSlipTop);

    private void DrawPaymentSlip(PdfPage page, Invoice invoice)
    {
        var (referenceType, reference) = SwissQrPayload.ReferenceFor(settings, invoice);
        var shownReference = referenceType == "QRR"
            ? SwissPayments.FormatQrReference(reference)
            : SwissPayments.FormatCreditorReference(reference);
        var amount = AmountForSlip(invoice.Amount);
        var iban = SwissPayments.FormatIban(settings.Iban);
        string[] creditor =
        [
            settings.CreditorName,
            $"{settings.CreditorStreet} {settings.CreditorBuildingNumber}",
            $"{settings.CreditorPostalCode} {settings.CreditorTown}",
        ];

        // Perforation: a dashed line above the slip and between receipt and payment part, with scissors.
        page.Text(X(5), Y(0) + 3, "Vor der Einzahlung abzutrennen", size: 6);
        page.Line(0, Y(0), PdfPage.Width, Y(0), 0.5, dashed: true);
        page.Line(X(62), Y(0), X(62), Y(105), 0.5, dashed: true);
        page.Scissors(X(10), Y(0) - 2.8, 9, vertical: false);
        page.Scissors(X(62) - 3.2, Y(10), 9, vertical: true);

        // Receipt (62 mm wide).
        page.Text(X(5), Y(10), "Empfangsschein", bold: true, size: 11);
        var cursor = Y(15);
        cursor = Block(page, X(5), cursor, "Konto / Zahlbar an", [iban, .. creditor], 6, 8, 9);
        cursor = Block(page, X(5), cursor - 18, "Referenz", [shownReference], 6, 8, 9);
        var debtor = Block(page, X(5), cursor - 18, "Zahlbar durch", [], 6, 8, 9);
        Frame(page, X(5), debtor - PdfPage.Mm(2) - PdfPage.Mm(20), PdfPage.Mm(52), PdfPage.Mm(20));

        page.Text(X(5), Y(72), "Währung", bold: true, size: 6);
        page.Text(X(5), Y(75.5), invoice.Currency, size: 8);
        page.Text(X(17), Y(72), "Betrag", bold: true, size: 6);
        page.Text(X(17), Y(75.5), amount, size: 8);
        page.Text(X(41.9), Y(91), "Annahmestelle", bold: true, size: 6);

        // Payment part (148 mm wide, starting at 62 mm).
        page.Text(X(67), Y(10), "Zahlteil", bold: true, size: 11);
        DrawQrCode(page, X(67), Y(17), SwissQrPayload.Build(settings, invoice));

        page.Text(X(67), Y(72), "Währung", bold: true, size: 8);
        page.Text(X(67), Y(76.5), invoice.Currency, size: 10);
        page.Text(X(87), Y(72), "Betrag", bold: true, size: 8);
        page.Text(X(87), Y(76.5), amount, size: 10);

        cursor = Y(10);
        cursor = Block(page, X(118), cursor, "Konto / Zahlbar an", [iban, .. creditor], 8, 10, 11);
        cursor = Block(page, X(118), cursor - 22, "Referenz", [shownReference], 8, 10, 11);
        cursor = Block(page, X(118), cursor - 22, "Zusätzliche Informationen", [SwissQrPayload.AdditionalInformation(invoice)], 8, 10, 11);
        debtor = Block(page, X(118), cursor - 22, "Zahlbar durch", [], 8, 10, 11);
        Frame(page, X(118), debtor - PdfPage.Mm(2) - PdfPage.Mm(25), PdfPage.Mm(65), PdfPage.Mm(25));
    }

    /// <summary>A heading and the lines below it; returns the y of the baseline of the last line (of the heading if there are none).</summary>
    private static double Block(
        PdfPage page, double x, double y, string heading, string[] lines, double headingSize, double textSize, double leading)
    {
        page.Text(x, y, heading, bold: true, size: headingSize);
        foreach (var line in lines)
        {
            y -= leading;
            page.Text(x, y, line, size: textSize);
        }

        return y;
    }

    /// <summary>The empty box for the payer's name and address: only its four corners are drawn.</summary>
    private static void Frame(PdfPage page, double x, double y, double width, double height)
    {
        var mark = PdfPage.Mm(3);
        foreach (var (cx, cy, dx, dy) in new[] { (x, y, 1, 1), (x + width, y, -1, 1), (x, y + height, 1, -1), (x + width, y + height, -1, -1) })
        {
            page.Line(cx, cy, cx + dx * mark, cy, 0.75);
            page.Line(cx, cy, cx, cy + dy * mark, 0.75);
        }
    }

    /// <summary>The QR code, 46 x 46 mm with its top left corner at (x, top), and the Swiss cross over its middle.</summary>
    private static void DrawQrCode(PdfPage page, double x, double top, string payload)
    {
        // The guidelines prescribe error correction level M.
        var code = QrCode.EncodeText(payload, QrCode.Ecc.Medium);
        var size = PdfPage.Mm(46);
        var module = size / code.Size;

        var rectangles = new List<(double, double, double, double)>();
        for (var row = 0; row < code.Size; row++)
        {
            for (var column = 0; column < code.Size; column++)
            {
                if (!code.GetModule(column, row))
                    continue;

                // Dark modules of a row are drawn as one bar.
                var start = column;
                while (column + 1 < code.Size && code.GetModule(column + 1, row))
                    column++;

                rectangles.Add((x + start * module, top - (row + 1) * module, (column - start + 1) * module, module));
            }
        }

        page.FillBlack(rectangles);

        // Swiss cross: a black square of 7 x 7 mm with a white border and a white cross.
        var centreX = x + size / 2;
        var centreY = top - size / 2;
        var cross = PdfPage.Mm(7);
        var border = PdfPage.Mm(0.8);
        page.FillRectangle(centreX - cross / 2 - border, centreY - cross / 2 - border, cross + 2 * border, cross + 2 * border, white: true);
        page.FillRectangle(centreX - cross / 2, centreY - cross / 2, cross, cross);
        var armWidth = cross * 6 / 32;
        var armLength = cross * 20 / 32;
        page.FillRectangle(centreX - armLength / 2, centreY - armWidth / 2, armLength, armWidth, white: true);
        page.FillRectangle(centreX - armWidth / 2, centreY - armLength / 2, armWidth, armLength, white: true);
    }

    // ---- formatting ----

    private static string StatusText(PaymentStatus status) => status switch
    {
        PaymentStatus.Open => "offen",
        PaymentStatus.Paid => "bezahlt",
        PaymentStatus.Cancelled => "storniert",
        _ => status.ToString(),
    };

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The amount in groups of three digits as the slip prints it: <c>1 234.50</c>.</summary>
    private static string AmountForSlip(decimal value)
    {
        var parts = value.ToString("0.00", CultureInfo.InvariantCulture).Split('.');
        var digits = parts[0];
        var grouped = new List<string>();
        for (var end = digits.Length; end > 0; end -= 3)
            grouped.Insert(0, digits[Math.Max(0, end - 3)..end]);

        return $"{string.Join(' ', grouped)}.{parts[1]}";
    }

    private static string Rate(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private string Date(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, _zone).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private string DateTimeText(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, _zone).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private string TimeText(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, _zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo FindDefaultZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

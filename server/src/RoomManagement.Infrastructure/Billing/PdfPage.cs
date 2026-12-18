using System.Globalization;
using System.Text;

namespace RoomManagement.Infrastructure.Billing;

/// <summary>
/// One A4 page of a PDF file, drawn with the standard fonts Helvetica, Helvetica-Bold and ZapfDingbats, which every PDF
/// viewer has, so that no font is embedded. Text is written in Latin-1, which covers German umlauts; characters beyond
/// it are replaced by a question mark. Coordinates are in points from the bottom left corner of the page.
/// </summary>
internal sealed class PdfPage
{
    public const double Width = 595.28;
    public const double Height = 841.89;
    public const double PointsPerMm = 72 / 25.4;

    private readonly StringBuilder _stream = new();

    public static double Mm(double millimetres) => millimetres * PointsPerMm;

    public void Text(double x, double y, string text, bool bold = false, double size = 10)
    {
        _stream.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(N(size)).Append(" Tf ")
            .Append(N(x)).Append(' ').Append(N(y)).Append(" Td (").Append(Escape(text)).Append(") Tj ET\n");
    }

    /// <summary>The scissors symbol, turned by <paramref name="quarterTurns"/> times 90 degrees clockwise.</summary>
    public void Scissors(double x, double y, double size, bool vertical)
    {
        var matrix = vertical ? "0 -1 1 0" : "1 0 0 1";
        _stream.Append("BT /F3 ").Append(N(size)).Append(" Tf ").Append(matrix).Append(' ').Append(N(x)).Append(' ')
            .Append(N(y)).Append(" Tm (\") Tj ET\n");
    }

    public void Line(double x1, double y1, double x2, double y2, double width = 0.5, bool dashed = false)
    {
        _stream.Append("q ").Append(N(width)).Append(" w ").Append(dashed ? "[3 2] 0 d " : "")
            .Append(N(x1)).Append(' ').Append(N(y1)).Append(" m ")
            .Append(N(x2)).Append(' ').Append(N(y2)).Append(" l S Q\n");
    }

    /// <summary>A filled rectangle; black unless <paramref name="white"/>.</summary>
    public void FillRectangle(double x, double y, double width, double height, bool white = false)
    {
        _stream.Append("q ").Append(white ? "1 g " : "0 g ").Append(Rectangle(x, y, width, height)).Append(" f Q\n");
    }

    /// <summary>Fills all of the rectangles in one go, so that touching ones leave no seam.</summary>
    public void FillBlack(IEnumerable<(double X, double Y, double Width, double Height)> rectangles)
    {
        _stream.Append("q 0 g ");
        foreach (var (x, y, width, height) in rectangles)
            _stream.Append(Rectangle(x, y, width, height)).Append(' ');
        _stream.Append("f Q\n");
    }

    public byte[] ToPdf()
    {
        var latin1 = Encoding.Latin1;
        var contentBytes = latin1.GetBytes(_stream.ToString());

        var objects = new List<byte[]>
        {
            latin1.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            latin1.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            latin1.GetBytes(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(Width)} {N(Height)}] /Contents 4 0 R " +
                "/Resources << /Font << /F1 5 0 R /F2 6 0 R /F3 7 0 R >> >> >>"),
            Concat(
                latin1.GetBytes($"<< /Length {contentBytes.Length} >>\nstream\n"), contentBytes,
                latin1.GetBytes("\nendstream")),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            latin1.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /ZapfDingbats >>"),
        };

        using var file = new MemoryStream();
        Write(file, "%PDF-1.4\n");

        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(file.Position);
            Write(file, $"{i + 1} 0 obj\n");
            file.Write(objects[i]);
            Write(file, "\nendobj\n");
        }

        var xref = file.Position;
        Write(file, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            Write(file, $"{offset:D10} 00000 n \n");

        Write(file, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return file.ToArray();
    }

    private static string Rectangle(double x, double y, double width, double height) =>
        $"{N(x)} {N(y)} {N(width)} {N(height)} re";

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void Write(Stream stream, string text) => stream.Write(Encoding.Latin1.GetBytes(text));

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    // Backslash and parentheses end or start a string in a PDF; characters beyond Latin-1 have no glyph in the font.
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is '\\' or '(' or ')')
                escaped.Append('\\').Append(character);
            else if (character < 0x20 || character > 0xFF)
                escaped.Append('?');
            else
                escaped.Append(character);
        }

        return escaped.ToString();
    }
}

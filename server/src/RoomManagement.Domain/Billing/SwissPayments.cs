using System.Numerics;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Billing;

/// <summary>
/// The parts of the Swiss payment standards that an invoice needs: IBAN, the QR reference of a QR-IBAN and the ISO 11649
/// creditor reference (SCOR) for an ordinary IBAN.
/// </summary>
public static class SwissPayments
{
    private static readonly int[] QrReferenceTable = [0, 9, 4, 6, 8, 2, 7, 1, 3, 5];

    /// <summary>Upper case and without spaces: the form in which an IBAN is stored and put into the QR code.</summary>
    public static string NormalizeIban(string? iban) =>
        new string((iban ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>The IBAN in blocks of four, as it is printed: <c>CH93 0076 2011 6238 5295 7</c>.</summary>
    public static string FormatIban(string iban) =>
        string.Join(' ', Chunks(NormalizeIban(iban), 4));

    /// <summary>True for a Swiss or Liechtenstein IBAN (21 characters) with correct check digits.</summary>
    public static bool IsValidSwissIban(string? iban)
    {
        var value = NormalizeIban(iban);
        if (value.Length != 21 || !(value.StartsWith("CH", StringComparison.Ordinal) || value.StartsWith("LI", StringComparison.Ordinal)))
            return false;
        if (!value.All(char.IsAsciiLetterOrDigit) || !char.IsAsciiDigit(value[2]) || !char.IsAsciiDigit(value[3]))
            return false;

        return Mod97(value[4..] + value[..4]) == 1;
    }

    /// <summary>
    /// True if the IBAN is a QR-IBAN, whose institution identifier (characters 5 to 9) lies between 30000 and 31999.
    /// Only an account with a QR-IBAN takes a QR reference; every other account takes an ISO 11649 reference or none.
    /// </summary>
    public static bool IsQrIban(string? iban)
    {
        var value = NormalizeIban(iban);
        return IsValidSwissIban(value) && int.TryParse(value.AsSpan(4, 5), out var iid) && iid is >= 30000 and <= 31999;
    }

    /// <summary>
    /// The 27 digit QR reference for the digits <paramref name="reference"/> (at most 26): padded with zeros at the front
    /// and followed by the modulo 10 check digit.
    /// </summary>
    public static string QrReference(string reference)
    {
        if (string.IsNullOrEmpty(reference) || reference.Length > 26 || !reference.All(char.IsAsciiDigit))
            throw new DomainException("A QR reference is made of 1 to 26 digits.");

        var body = reference.PadLeft(26, '0');
        var carry = 0;
        foreach (var digit in body)
            carry = QrReferenceTable[(carry + (digit - '0')) % 10];

        return body + (char)('0' + (10 - carry) % 10);
    }

    /// <summary>The QR reference in blocks as it is printed: two digits, then groups of five.</summary>
    public static string FormatQrReference(string qrReference) =>
        qrReference.Length == 27 ? qrReference[..2] + " " + string.Join(' ', Chunks(qrReference[2..], 5)) : qrReference;

    /// <summary>The ISO 11649 creditor reference: <c>RF</c>, two check digits and the <paramref name="reference"/> (letters and digits, at most 21).</summary>
    public static string CreditorReference(string reference)
    {
        var body = (reference ?? "").ToUpperInvariant();
        if (body.Length is 0 or > 21 || !body.All(char.IsAsciiLetterOrDigit))
            throw new DomainException("A creditor reference is made of 1 to 21 letters and digits.");

        var check = 98 - Mod97(body + "RF00");
        return $"RF{check:D2}{body}";
    }

    /// <summary>The creditor reference in blocks of four.</summary>
    public static string FormatCreditorReference(string reference) => string.Join(' ', Chunks(reference, 4));

    // The remainder of the number that the text stands for, with letters read as 10 (A) to 35 (Z).
    private static int Mod97(string text)
    {
        var digits = string.Concat(text.Select(c => char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString()));
        return (int)(BigInteger.Parse(digits) % 97);
    }

    private static IEnumerable<string> Chunks(string text, int size)
    {
        for (var i = 0; i < text.Length; i += size)
            yield return text.Substring(i, Math.Min(size, text.Length - i));
    }
}

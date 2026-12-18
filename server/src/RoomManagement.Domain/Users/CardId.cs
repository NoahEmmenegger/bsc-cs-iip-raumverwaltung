using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Users;

/// <summary>Identifier of a user's NFC card, e.g. <c>04a2245b</c>. Case-insensitive.</summary>
public sealed partial record CardId
{
    public const int MaxLength = 64;

    public string Value { get; }

    private CardId(string value) => Value = value;

    public static CardId Create(string? value) =>
        TryCreate(value, out var cardId, out var error) ? cardId : throw new DomainException(error);

    /// <summary>Like <see cref="Create"/>, but reports an invalid value through <paramref name="error"/> instead of throwing.</summary>
    public static bool TryCreate(
        string? value, [NotNullWhen(true)] out CardId? cardId, [NotNullWhen(false)] out string? error)
    {
        var normalized = value?.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(normalized))
            error = "Card id must not be empty.";
        else if (normalized.Length > MaxLength)
            error = $"Card id must not be longer than {MaxLength} characters.";
        else if (!AllowedCharacters().IsMatch(normalized))
            error = "Card id may only contain letters, digits, '-' and '_'.";
        else
        {
            cardId = new CardId(normalized);
            error = null;
            return true;
        }

        cardId = null;
        return false;
    }

    public override string ToString() => Value;

    [GeneratedRegex("^[a-z0-9_-]+$")]
    private static partial Regex AllowedCharacters();
}

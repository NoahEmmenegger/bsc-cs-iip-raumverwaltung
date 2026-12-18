using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Terminals;

/// <summary>Proof that a user entered the right PIN at a terminal a moment ago.</summary>
public sealed record TerminalTicket(string Value, DateTimeOffset ExpiresAt);

/// <summary>
/// Ties the steps at a terminal together. Entering the PIN hands out a ticket for that user at that reader; checking in,
/// checking out and booking at the terminal require it.
/// </summary>
public interface ITerminalTicketService
{
    TerminalTicket Issue(Guid userId, ReaderId readerId, DateTimeOffset now);

    /// <summary>True if <paramref name="ticket"/> was issued for this user at this reader and has not expired.</summary>
    bool IsValid(string? ticket, Guid userId, ReaderId readerId, DateTimeOffset now);
}

/// <summary>
/// A ticket is <c>{expiry in Unix seconds}.{HMAC-SHA256}</c>. The signature covers the user, the reader and the expiry,
/// so a ticket cannot be moved to another user or reader, nor given a later expiry, without the key.
/// </summary>
public sealed class HmacTerminalTicketService : ITerminalTicketService
{
    public static readonly TimeSpan ValidFor = TimeSpan.FromMinutes(2);

    public const int MinKeyLength = 32;

    private readonly byte[] _key;

    public HmacTerminalTicketService(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < MinKeyLength)
            throw new ArgumentException($"The key must be at least {MinKeyLength} bytes long.", nameof(key));

        _key = key;
    }

    /// <param name="configuredKey">
    /// The key from the configuration (<c>Terminal:TicketKey</c>). Without one the service makes a random key that lives
    /// as long as the process: after a restart only the tickets that are still valid (a couple of minutes) are lost, which
    /// suits a single instance. Several instances need the same configured key.
    /// </param>
    public static HmacTerminalTicketService FromKey(string? configuredKey)
    {
        if (string.IsNullOrWhiteSpace(configuredKey))
            return new HmacTerminalTicketService(RandomNumberGenerator.GetBytes(MinKeyLength));

        var key = Encoding.UTF8.GetBytes(configuredKey);
        if (key.Length < MinKeyLength)
        {
            throw new InvalidOperationException(
                $"The terminal ticket key (Terminal:TicketKey) must be at least {MinKeyLength} characters long.");
        }

        return new HmacTerminalTicketService(key);
    }

    public TerminalTicket Issue(Guid userId, ReaderId readerId, DateTimeOffset now)
    {
        var expires = (now.ToUniversalTime() + ValidFor).ToUnixTimeSeconds();
        var value = $"{expires}.{Base64Url.EncodeToString(Sign(userId, readerId, expires))}";

        return new TerminalTicket(value, DateTimeOffset.FromUnixTimeSeconds(expires));
    }

    public bool IsValid(string? ticket, Guid userId, ReaderId readerId, DateTimeOffset now)
    {
        if (ticket?.Split('.') is not [var expiresText, var signatureText]
            || !long.TryParse(expiresText, NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
            || now.ToUniversalTime().ToUnixTimeSeconds() >= expires)
        {
            return false;
        }

        // The ticket comes from a request header, so anything can be in it. The decoder throws on characters that
        // are not Base64Url, hence the check first.
        if (!Base64Url.IsValid(signatureText, out var signatureLength) || signatureLength != SHA256.HashSizeInBytes)
            return false;

        Span<byte> signature = stackalloc byte[SHA256.HashSizeInBytes];
        Base64Url.DecodeFromChars(signatureText, signature);

        return CryptographicOperations.FixedTimeEquals(Sign(userId, readerId, expires), signature);
    }

    private byte[] Sign(Guid userId, ReaderId readerId, long expires) =>
        HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{userId:N}|{readerId.Value}|{expires}"));
}

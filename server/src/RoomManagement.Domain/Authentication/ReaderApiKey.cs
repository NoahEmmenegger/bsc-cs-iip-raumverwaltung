using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Domain.Authentication;

/// <summary>
/// The API key of a room's scanner (its NFC reader with the display), with which it books its own room. The scanner
/// holds a random key; the server stores only the SHA-256 hash of it, so a copy of the database cannot be used to act
/// as a scanner.
/// </summary>
/// <remarks>
/// A scanner has at most one key. The key belongs to the reader, not to a room: if the reader is moved, the key moves
/// with it. It does not expire; it ends when it is replaced or removed.
/// </remarks>
public class ReaderApiKey
{
    private const int KeySizeInBytes = 32;

    /// <summary>Length of a key: 32 bytes as unpadded Base64 for URLs (letters, digits, <c>-</c> and <c>_</c>).</summary>
    public const int KeyLength = 43;

    /// <summary>Length of <see cref="KeyHash"/>: a SHA-256 hash as hexadecimal text.</summary>
    public const int KeyHashLength = SHA256.HashSizeInBytes * 2;

    public ReaderId ReaderId { get; private set; }

    /// <summary>SHA-256 of the key as lowercase hexadecimal text.</summary>
    public string KeyHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private ReaderApiKey(ReaderId readerId, string keyHash, DateTimeOffset createdAt)
    {
        ReaderId = readerId;
        KeyHash = keyHash;
        CreatedAt = createdAt;
    }

    /// <summary>Makes the first key of a reader.</summary>
    /// <param name="key">The new key. This is the only moment it exists in plain text on the server.</param>
    public static ReaderApiKey Issue(ReaderId readerId, DateTimeOffset now, out string key)
    {
        ArgumentNullException.ThrowIfNull(readerId);
        key = NewKey();

        return new ReaderApiKey(readerId, HashKey(key), now.ToUniversalTime());
    }

    /// <summary>Replaces the key; the previous one stops working.</summary>
    /// <param name="key">The new key, see <see cref="Issue"/>.</param>
    public void Renew(DateTimeOffset now, out string key)
    {
        key = NewKey();
        KeyHash = HashKey(key);
        CreatedAt = now.ToUniversalTime();
    }

    /// <summary>The hash under which this key is stored.</summary>
    public static string HashKey(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(key)));

    /// <summary>True if the text has the shape of a key, so that anything else can be refused without a lookup.</summary>
    public static bool IsWellFormedKey([NotNullWhen(true)] string? key) => key is { Length: KeyLength } && Base64Url.IsValid(key);

    // 256 random bits cannot be guessed, so a plain fast hash is enough to protect them.
    private static string NewKey() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(KeySizeInBytes));
}

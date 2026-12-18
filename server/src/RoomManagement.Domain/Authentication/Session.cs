using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Authentication;

/// <summary>
/// A login of a user at the web interface. The browser holds a random token in a cookie; the server stores only the
/// SHA-256 hash of it, so a copy of the database cannot be used to take over a session.
/// </summary>
/// <remarks>
/// The token is 256 bits from a cryptographic random number generator, so unlike a password it cannot be guessed and a
/// plain fast hash is enough to protect it. A session ends when it expires or when the user logs out.
/// </remarks>
public class Session
{
    /// <summary>How long a login lasts. It is not extended by use.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private const int TokenSizeInBytes = 32;

    /// <summary>Length of a token: 32 bytes as unpadded Base64 for URLs (letters, digits, <c>-</c> and <c>_</c>).</summary>
    public const int TokenLength = 43;

    /// <summary>Length of <see cref="TokenHash"/>: a SHA-256 hash as hexadecimal text.</summary>
    public const int TokenHashLength = SHA256.HashSizeInBytes * 2;

    /// <summary>SHA-256 of the token as lowercase hexadecimal text; the key of the session.</summary>
    public string TokenHash { get; private set; }

    public Guid UserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }

    private Session(string tokenHash, Guid userId, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        TokenHash = tokenHash;
        UserId = userId;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    /// <summary>Starts a session for the user.</summary>
    /// <param name="token">The new token. This is the only moment it exists in plain text on the server.</param>
    public static Session Start(Guid userId, DateTimeOffset now, out string token)
    {
        if (userId == Guid.Empty)
            throw new DomainException("User id is required.");

        token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenSizeInBytes));
        now = now.ToUniversalTime();

        return new Session(HashToken(token), userId, now, now + Lifetime);
    }

    /// <summary>A session is over at the moment it expires.</summary>
    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    /// <summary>The key under which the session of this token is stored.</summary>
    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    /// <summary>True if the text has the shape of a token, so that anything else can be refused without a lookup.</summary>
    public static bool IsWellFormedToken([NotNullWhen(true)] string? token) =>
        token is { Length: TokenLength } && Base64Url.IsValid(token);
}

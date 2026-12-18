using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Authentication;

public enum PinCheckResult
{
    Verified,
    Wrong,

    /// <summary>Too many wrong attempts: nothing is checked until <see cref="UserPin.LockedUntil"/>.</summary>
    Locked,
}

/// <summary>
/// The PIN a user enters at a terminal after holding their card to it. The API never sees the PIN: the terminal sends
/// a SHA-256 hash of it (the "client hash", see <see cref="IsWellFormed"/>), and only a salted hash of that client hash
/// is stored.
/// </summary>
/// <remarks>
/// A PIN has few possible values, so no hash protects it from someone who can read the database. What protects it
/// is the limit on wrong attempts: after <see cref="MaxFailedAttempts"/> of them the PIN is locked for
/// <see cref="LockDuration"/>, and only a right PIN or a new PIN resets the counter, so once the limit was reached a
/// single further wrong attempt locks it again.
/// </remarks>
public class UserPin
{
    public const int MaxFailedAttempts = 5;

    /// <summary>Length of the client hash: a SHA-256 hash as hexadecimal text.</summary>
    public const int ClientHashLength = SHA256.HashSizeInBytes * 2;

    /// <summary>Size of the column that holds <see cref="PinHash"/>.</summary>
    public const int PinHashMaxLength = 200;

    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private const string Algorithm = "pbkdf2-sha256";
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int DerivedKeySize = 32;

    public Guid UserId { get; private set; }

    /// <summary>
    /// <c>pbkdf2-sha256$iterations$salt$hash</c> (salt and hash in Base64) of the client hash. It states its own
    /// parameters, so they can be raised later without invalidating the PINs that exist.
    /// </summary>
    public string PinHash { get; private set; }

    public int FailedAttempts { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset SetAt { get; private set; }

    private UserPin(Guid userId, string pinHash, DateTimeOffset setAt)
    {
        UserId = userId;
        PinHash = pinHash;
        SetAt = setAt;
    }

    /// <param name="clientHash">The hash the terminal computed from the PIN; see <see cref="IsWellFormed"/>.</param>
    public static UserPin Create(Guid userId, string clientHash, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
            throw new DomainException("User id is required.");

        return new UserPin(userId, Derive(clientHash), now.ToUniversalTime());
    }

    /// <summary>Replaces the PIN. The failed attempts and a lock are gone with the old PIN.</summary>
    public void Replace(string clientHash, DateTimeOffset now)
    {
        PinHash = Derive(clientHash);
        SetAt = now.ToUniversalTime();
        FailedAttempts = 0;
        LockedUntil = null;
    }

    public bool IsLocked(DateTimeOffset now) => LockedUntil is { } until && now < until;

    /// <summary>
    /// Checks a PIN and records the outcome. While locked, nothing is checked and nothing is counted. A wrong PIN is
    /// counted and locks the PIN when it reaches <see cref="MaxFailedAttempts"/> (the result is then
    /// <see cref="PinCheckResult.Locked"/>); a right PIN resets the counter.
    /// </summary>
    public PinCheckResult Check(string? clientHash, DateTimeOffset now)
    {
        if (IsLocked(now))
            return PinCheckResult.Locked;

        if (Matches(clientHash))
        {
            FailedAttempts = 0;
            LockedUntil = null;
            return PinCheckResult.Verified;
        }

        FailedAttempts++;
        if (FailedAttempts < MaxFailedAttempts)
            return PinCheckResult.Wrong;

        LockedUntil = now.ToUniversalTime() + LockDuration;
        return PinCheckResult.Locked;
    }

    /// <summary>True if <paramref name="clientHash"/> has the shape of a SHA-256 hash: 64 hexadecimal characters.</summary>
    public static bool IsWellFormed([NotNullWhen(true)] string? clientHash) =>
        clientHash is { Length: ClientHashLength } && clientHash.All(char.IsAsciiHexDigit);

    private bool Matches(string? clientHash)
    {
        if (!IsWellFormed(clientHash))
            return false;

        var parts = PinHash.Split('$');
        if (parts is not [Algorithm, var iterationsText, var saltText, var hashText]
            || !int.TryParse(iterationsText, out var iterations)
            || !TryFromBase64(saltText, out var salt)
            || !TryFromBase64(hashText, out var expected))
        {
            return false; // a stored value that cannot be read never matches
        }

        return CryptographicOperations.FixedTimeEquals(Pbkdf2(clientHash, salt, iterations, expected.Length), expected);
    }

    private static string Derive(string clientHash)
    {
        if (!IsWellFormed(clientHash))
            throw new DomainException($"The PIN hash must be {ClientHashLength} hexadecimal characters.");

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Pbkdf2(clientHash, salt, Iterations, DerivedKeySize);

        return $"{Algorithm}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    // Upper and lower case spell the same hash, so the case of the hexadecimal text does not matter.
    private static byte[] Pbkdf2(string clientHash, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.ASCII.GetBytes(clientHash.ToLowerInvariant()), salt, iterations, HashAlgorithmName.SHA256, length);

    private static bool TryFromBase64(string text, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}

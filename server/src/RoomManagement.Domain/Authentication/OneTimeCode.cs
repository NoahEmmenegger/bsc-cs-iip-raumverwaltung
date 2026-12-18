using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Authentication;

/// <summary>
/// The one-time code a user authenticates with at an NFC reader. It is valid for a short time
/// (<see cref="ValidFor"/>), works once and is locked after <see cref="MaxFailedAttempts"/> wrong guesses.
/// A user has at most one code: issuing a new one replaces the old one.
/// </summary>
/// <remarks>
/// Only a hash of the code is stored, so the code does not sit in the database or its backups in clear text.
/// The code is short and short-lived, so this is no protection against someone who can read the database
/// while a code is still valid; the limit on wrong guesses is what protects it from being guessed.
/// </remarks>
public class OneTimeCode
{
    public const int CodeLength = 6;
    public const int MaxFailedAttempts = 5;

    /// <summary>Length of <see cref="CodeHash"/>: the SHA-256 hash as hexadecimal text.</summary>
    public const int CodeHashLength = SHA256.HashSizeInBytes * 2;

    public static readonly TimeSpan ValidFor = TimeSpan.FromSeconds(60);

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string CodeHash { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? UsedAt { get; private set; }
    public int FailedAttempts { get; private set; }

    private OneTimeCode(Guid id, Guid userId, string codeHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Id = id;
        UserId = userId;
        CodeHash = codeHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    /// <param name="code">The code to hand to the user. It is not stored and cannot be read again.</param>
    public static OneTimeCode Issue(Guid userId, DateTimeOffset now, out string code)
    {
        if (userId == Guid.Empty)
            throw new DomainException("User id is required.");

        code = GenerateCode();
        now = now.ToUniversalTime();

        return new OneTimeCode(Guid.NewGuid(), userId, Hash(userId, code), now, now + ValidFor);
    }

    /// <summary>Replaces the code with a new one: the old code stops working and the failed attempts start over.</summary>
    /// <param name="code">The new code to hand to the user. It is not stored and cannot be read again.</param>
    public void Reissue(DateTimeOffset now, out string code)
    {
        code = GenerateCode();
        now = now.ToUniversalTime();

        CodeHash = Hash(UserId, code);
        CreatedAt = now;
        ExpiresAt = now + ValidFor;
        UsedAt = null;
        FailedAttempts = 0;
    }

    /// <summary>True while the code can still be redeemed: it is not used, not expired and not locked.</summary>
    public bool IsRedeemable(DateTimeOffset now) =>
        UsedAt is null && now < ExpiresAt && FailedAttempts < MaxFailedAttempts;

    /// <summary>
    /// Uses the code up if <paramref name="code"/> is right and the code is still redeemable. A wrong guess is
    /// counted; a code that can no longer be redeemed is rejected without counting.
    /// </summary>
    public bool TryRedeem(string? code, DateTimeOffset now)
    {
        if (!IsRedeemable(now))
            return false;

        if (!Matches(code))
        {
            FailedAttempts++;
            return false;
        }

        UsedAt = now.ToUniversalTime();
        return true;
    }

    /// <summary>True if <paramref name="code"/> has the shape of a code: exactly <see cref="CodeLength"/> digits.</summary>
    public static bool IsWellFormed([NotNullWhen(true)] string? code) =>
        code is { Length: CodeLength } && code.All(char.IsAsciiDigit);

    private bool Matches(string? code) =>
        IsWellFormed(code)
        && CryptographicOperations.FixedTimeEquals(HashBytes(UserId, code), Convert.FromHexString(CodeHash));

    // The user id is part of the hash so that two users with the same code do not end up with the same hash.
    private static byte[] HashBytes(Guid userId, string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:N}:{code}"));

    private static string Hash(Guid userId, string code) => Convert.ToHexString(HashBytes(userId, code));

    private static string GenerateCode()
    {
        Span<char> digits = stackalloc char[CodeLength];
        for (var i = 0; i < digits.Length; i++)
            digits[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));

        return new string(digits);
    }
}

using System.Security.Cryptography;
using System.Text;

namespace RoomManagement.Application.Authentication;

/// <summary>
/// PBKDF2 with HMAC-SHA256 and a random salt per password. The stored text is
/// <c>pbkdf2-sha256$iterations$salt$hash</c> (salt and hash in Base64), so it states its own parameters: raising
/// <see cref="DefaultIterations"/> later does not invalidate the passwords that exist.
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    /// <summary>The number of rounds that OWASP recommends for PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 600_000;

    private const string Algorithm = "pbkdf2-sha256";
    private const int SaltSize = 16;
    private const int DerivedKeySize = 32;

    private readonly int _iterations;

    // Something to compare with when there is nothing to compare with. Made on first use, with the same parameters.
    private readonly Lazy<string> _dummyHash;

    /// <param name="iterations">How many rounds new hashes take; tests use a small number to stay fast.</param>
    public Pbkdf2PasswordHasher(int iterations = DefaultIterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);

        _iterations = iterations;
        _dummyHash = new Lazy<string>(() => HashWith(_iterations, Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))));
    }

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        return HashWith(_iterations, password);
    }

    public bool Verify(string password, string? storedHash)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (storedHash is null)
        {
            Verify(password, _dummyHash.Value);
            return false;
        }

        var parts = storedHash.Split('$');
        if (parts is not [Algorithm, var iterationsText, var saltText, var hashText]
            || !int.TryParse(iterationsText, out var storedIterations)
            || storedIterations <= 0
            || !TryFromBase64(saltText, out var salt)
            || !TryFromBase64(hashText, out var expected)
            || expected.Length == 0)
        {
            return false; // a stored value that cannot be read never matches
        }

        return CryptographicOperations.FixedTimeEquals(
            Pbkdf2(password, salt, storedIterations, expected.Length), expected);
    }

    private static string HashWith(int iterations, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Pbkdf2(password, salt, iterations, DerivedKeySize);

        return $"{Algorithm}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static byte[] Pbkdf2(string password, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, length);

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

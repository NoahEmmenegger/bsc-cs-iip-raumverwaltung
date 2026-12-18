namespace RoomManagement.Application.Authentication;

/// <summary>Turns passwords into hashes that are safe to store, and checks a password against such a hash.</summary>
public interface IPasswordHasher
{
    /// <summary>A salted, deliberately slow hash of the password. Hashing the same password twice gives two different hashes.</summary>
    string Hash(string password);

    /// <summary>
    /// True if the password belongs to the hash. A hash that cannot be read never matches. Pass null when there is no
    /// hash to compare with (an unknown user): the call then takes as long as a real check and answers false, so the
    /// time it takes does not reveal whether the user exists.
    /// </summary>
    bool Verify(string password, string? storedHash);
}

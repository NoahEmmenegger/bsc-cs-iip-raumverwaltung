using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Authentication;

public enum CredentialCheckResult
{
    Verified,
    Wrong,

    /// <summary>Too many wrong attempts: nothing is checked until <see cref="UserCredential.LockedUntil"/>.</summary>
    Locked,
}

/// <summary>
/// How a user logs in to the web interface: the salted hash of their password. A user without a credential cannot log
/// in (this is every user that was created with <c>POST /users</c>); registering creates the user and the credential
/// together.
/// </summary>
/// <remarks>
/// A password can be guessed, so the number of wrong attempts is limited: after <see cref="MaxFailedAttempts"/> of them
/// the login is locked for <see cref="LockDuration"/>. Only a right password resets the counter, so once the limit was
/// reached a single further wrong attempt locks it again. The password itself never reaches this class: the caller
/// hashes and compares it and tells the credential whether it matched (see <c>IPasswordHasher</c>).
/// </remarks>
public class UserCredential
{
    public const int MinPasswordLength = 8;

    /// <summary>Long enough for any passphrase, short enough that nobody can make the server hash megabytes.</summary>
    public const int MaxPasswordLength = 128;

    public const int MaxFailedAttempts = 5;

    /// <summary>Size of the column that holds <see cref="PasswordHash"/>.</summary>
    public const int PasswordHashMaxLength = 200;

    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public Guid UserId { get; private set; }

    /// <summary>The hash exactly as <c>IPasswordHasher</c> made it; it states its own algorithm and parameters.</summary>
    public string PasswordHash { get; private set; }

    public int FailedAttempts { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset SetAt { get; private set; }

    private UserCredential(Guid userId, string passwordHash, DateTimeOffset setAt)
    {
        UserId = userId;
        PasswordHash = passwordHash;
        SetAt = setAt;
    }

    public static UserCredential Create(Guid userId, string passwordHash, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
            throw new DomainException("User id is required.");
        return new UserCredential(userId, ValidateHash(passwordHash), now.ToUniversalTime());
    }

    private static string ValidateHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("The password hash is required.");
        if (passwordHash.Length > PasswordHashMaxLength)
            throw new DomainException($"The password hash must not be longer than {PasswordHashMaxLength} characters.");

        return passwordHash;
    }

    /// <summary>Sets a new password: forgets the wrong attempts and lifts a lock.</summary>
    public void Replace(string passwordHash, DateTimeOffset now)
    {
        PasswordHash = ValidateHash(passwordHash);
        FailedAttempts = 0;
        LockedUntil = null;
        SetAt = now.ToUniversalTime();
    }

    public bool IsLocked(DateTimeOffset now) => LockedUntil is { } until && now < until;

    /// <summary>
    /// Records the outcome of a password check that the caller did. While locked, nothing is counted and the answer is
    /// <see cref="CredentialCheckResult.Locked"/> even for a right password. A wrong password is counted and locks the
    /// login when it reaches <see cref="MaxFailedAttempts"/> (the result is then <see cref="CredentialCheckResult.Locked"/>);
    /// a right password resets the counter.
    /// </summary>
    public CredentialCheckResult RecordAttempt(bool passwordMatched, DateTimeOffset now)
    {
        if (IsLocked(now))
            return CredentialCheckResult.Locked;

        if (passwordMatched)
        {
            FailedAttempts = 0;
            LockedUntil = null;
            return CredentialCheckResult.Verified;
        }

        FailedAttempts++;
        if (FailedAttempts < MaxFailedAttempts)
            return CredentialCheckResult.Wrong;

        LockedUntil = now.ToUniversalTime() + LockDuration;
        return CredentialCheckResult.Locked;
    }
}

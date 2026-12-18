using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Authentication;

public class UserCredentialTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Hash = "pbkdf2-sha256$600000$c2FsdA==$aGFzaA==";

    private static UserCredential NewCredential() => UserCredential.Create(UserId, Hash, Now);

    /// <summary>Makes <paramref name="count"/> wrong attempts at <paramref name="now"/>.</summary>
    private static void GuessWrong(UserCredential credential, int count, DateTimeOffset now)
    {
        for (var i = 0; i < count; i++)
            credential.RecordAttempt(passwordMatched: false, now);
    }

    // ---- creating ----

    [Fact]
    public void Create_SetsPropertiesAndStartsWithoutFailedAttempts()
    {
        var credential = NewCredential();

        Assert.Equal(UserId, credential.UserId);
        Assert.Equal(Hash, credential.PasswordHash);
        Assert.Equal(Now, credential.SetAt);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Null(credential.LockedUntil);
        Assert.False(credential.IsLocked(Now));
    }

    [Fact]
    public void Create_ConvertsTheTimeToUtc()
    {
        var credential = UserCredential.Create(UserId, Hash, new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, credential.SetAt.Offset);
        Assert.Equal(Now, credential.SetAt);
    }

    [Fact]
    public void Create_EmptyUserId_Throws()
    {
        Assert.Throws<DomainException>(() => UserCredential.Create(Guid.Empty, Hash, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutAHash_Throws(string hash)
    {
        Assert.Throws<DomainException>(() => UserCredential.Create(UserId, hash, Now));
    }

    [Fact]
    public void Create_AHashThatDoesNotFitTheColumn_Throws()
    {
        var tooLong = new string('x', UserCredential.PasswordHashMaxLength + 1);

        Assert.Throws<DomainException>(() => UserCredential.Create(UserId, tooLong, Now));
    }

    // ---- recording attempts ----

    [Fact]
    public void ARightPassword_IsVerified()
    {
        var credential = NewCredential();

        Assert.Equal(CredentialCheckResult.Verified, credential.RecordAttempt(passwordMatched: true, Now));
        Assert.Equal(0, credential.FailedAttempts);
    }

    [Fact]
    public void AWrongPassword_IsCounted()
    {
        var credential = NewCredential();

        Assert.Equal(CredentialCheckResult.Wrong, credential.RecordAttempt(passwordMatched: false, Now));
        Assert.Equal(1, credential.FailedAttempts);
        Assert.False(credential.IsLocked(Now));
    }

    [Fact]
    public void ARightPassword_ResetsTheCounter()
    {
        var credential = NewCredential();
        GuessWrong(credential, UserCredential.MaxFailedAttempts - 1, Now);

        credential.RecordAttempt(passwordMatched: true, Now);

        Assert.Equal(0, credential.FailedAttempts);
        // Four more wrong attempts do not lock it: the counter started from zero.
        GuessWrong(credential, UserCredential.MaxFailedAttempts - 1, Now);
        Assert.False(credential.IsLocked(Now));
    }

    [Fact]
    public void TheLastAllowedWrongAttempt_LocksForFifteenMinutes()
    {
        var credential = NewCredential();
        GuessWrong(credential, UserCredential.MaxFailedAttempts - 1, Now);

        var result = credential.RecordAttempt(passwordMatched: false, Now);

        Assert.Equal(CredentialCheckResult.Locked, result);
        Assert.Equal(Now + TimeSpan.FromMinutes(15), credential.LockedUntil);
        Assert.True(credential.IsLocked(Now));
        Assert.True(credential.IsLocked(Now.AddMinutes(14).AddSeconds(59)));
        Assert.False(credential.IsLocked(Now.AddMinutes(15))); // the lock ends at the very moment
    }

    [Fact]
    public void WhileLocked_NothingIsChecked_NothingIsCounted_AndTheRightPasswordIsRefused()
    {
        var credential = NewCredential();
        GuessWrong(credential, UserCredential.MaxFailedAttempts, Now);
        var lockedUntil = credential.LockedUntil;
        var failed = credential.FailedAttempts;

        var withTheRightPassword = credential.RecordAttempt(passwordMatched: true, Now.AddMinutes(5));
        var withAWrongPassword = credential.RecordAttempt(passwordMatched: false, Now.AddMinutes(5));

        Assert.Equal(CredentialCheckResult.Locked, withTheRightPassword);
        Assert.Equal(CredentialCheckResult.Locked, withAWrongPassword);
        Assert.Equal(failed, credential.FailedAttempts);
        Assert.Equal(lockedUntil, credential.LockedUntil); // a guesser cannot keep the lock going
    }

    [Fact]
    public void AfterTheLock_TheRightPasswordWorksAgain_AndResetsTheCounter()
    {
        var credential = NewCredential();
        GuessWrong(credential, UserCredential.MaxFailedAttempts, Now);
        var later = Now.AddMinutes(15);

        var result = credential.RecordAttempt(passwordMatched: true, later);

        Assert.Equal(CredentialCheckResult.Verified, result);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Null(credential.LockedUntil);
    }

    [Fact]
    public void AfterTheLock_OneMoreWrongAttempt_LocksAgain()
    {
        var credential = NewCredential();
        GuessWrong(credential, UserCredential.MaxFailedAttempts, Now);
        var later = Now.AddMinutes(15);

        var result = credential.RecordAttempt(passwordMatched: false, later);

        // Only a right password resets the counter, so the limit is still reached: after a lock a guesser gets one
        // more try, not five.
        Assert.Equal(CredentialCheckResult.Locked, result);
        Assert.Equal(later + UserCredential.LockDuration, credential.LockedUntil);
    }

    [Fact]
    public void TheLockIsCountedInUtc_WhateverOffsetTheTimeHas()
    {
        var credential = NewCredential();
        var withOffset = new DateTimeOffset(2026, 11, 2, 11, 0, 0, TimeSpan.FromHours(2)); // 09:00 UTC

        GuessWrong(credential, UserCredential.MaxFailedAttempts, withOffset);

        Assert.Equal(TimeSpan.Zero, credential.LockedUntil!.Value.Offset);
        Assert.Equal(Now + UserCredential.LockDuration, credential.LockedUntil);
    }

    [Fact]
    public void Replace_SetsTheNewHash_ForgetsTheAttempts_AndLiftsALock()
    {
        var now = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
        var credential = UserCredential.Create(Guid.NewGuid(), "old hash", now);
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            credential.RecordAttempt(false, now);

        credential.Replace("new hash", now.AddMinutes(1));

        Assert.Equal("new hash", credential.PasswordHash);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.False(credential.IsLocked(now.AddMinutes(1)));
        Assert.Equal(now.AddMinutes(1), credential.SetAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Replace_WithoutAHash_IsRefused(string hash)
    {
        var credential = UserCredential.Create(Guid.NewGuid(), "old hash", DateTimeOffset.UnixEpoch);

        Assert.Throws<DomainException>(() => credential.Replace(hash, DateTimeOffset.UnixEpoch));
        Assert.Equal("old hash", credential.PasswordHash);
    }
}

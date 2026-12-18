using System.Security.Cryptography;
using System.Text;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Authentication;

public class UserPinTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    /// <summary>The hash a terminal sends for a PIN of the card 04a2245b: SHA-256 of "04a2245b:{pin}" in hexadecimal.</summary>
    private static string Hash(string pin) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"04a2245b:{pin}")));

    private static readonly string RightHash = Hash("1234");
    private static readonly string WrongHash = Hash("0000");

    private static UserPin NewPin() => UserPin.Create(UserId, RightHash, Now);

    /// <summary>Makes <paramref name="count"/> wrong attempts at <paramref name="now"/>.</summary>
    private static void GuessWrong(UserPin pin, int count, DateTimeOffset now)
    {
        for (var i = 0; i < count; i++)
            pin.Check(WrongHash, now);
    }

    // ---- creating ----

    [Fact]
    public void Create_SetsPropertiesAndStartsWithoutFailedAttempts()
    {
        var pin = NewPin();

        Assert.Equal(UserId, pin.UserId);
        Assert.Equal(Now, pin.SetAt);
        Assert.Equal(0, pin.FailedAttempts);
        Assert.Null(pin.LockedUntil);
        Assert.False(pin.IsLocked(Now));
    }

    [Fact]
    public void Create_ConvertsTheTimeToUtc()
    {
        var pin = UserPin.Create(UserId, RightHash, new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, pin.SetAt.Offset);
        Assert.Equal(Now, pin.SetAt);
    }

    [Fact]
    public void Create_EmptyUserId_Throws()
    {
        Assert.Throws<DomainException>(() => UserPin.Create(Guid.Empty, RightHash, Now));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef")] // too short
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")] // 64 characters, not hexadecimal
    public void Create_AHashThatIsNotASha256Hash_Throws(string clientHash)
    {
        Assert.Throws<DomainException>(() => UserPin.Create(UserId, clientHash, Now));
    }

    [Fact]
    public void Create_AHashThatIsTooLong_Throws()
    {
        Assert.Throws<DomainException>(() => UserPin.Create(UserId, RightHash + "0", Now));
    }

    [Fact]
    public void TheStoredValue_IsNotTheHashThatWasSent_AndStatesItsParameters()
    {
        var pin = NewPin();

        Assert.DoesNotContain(RightHash, pin.PinHash, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("pbkdf2-sha256$", pin.PinHash);
        Assert.True(pin.PinHash.Length <= UserPin.PinHashMaxLength);
    }

    [Fact]
    public void TheStoredValue_IsSalted_SoTheSameHashIsStoredDifferentlyEachTime()
    {
        var first = NewPin();
        var second = NewPin();

        Assert.NotEqual(first.PinHash, second.PinHash);
        Assert.Equal(PinCheckResult.Verified, first.Check(RightHash, Now));
        Assert.Equal(PinCheckResult.Verified, second.Check(RightHash, Now));
    }

    // ---- checking ----

    [Fact]
    public void Check_RightPin_IsVerified()
    {
        var pin = NewPin();

        Assert.Equal(PinCheckResult.Verified, pin.Check(RightHash, Now));
        Assert.Equal(0, pin.FailedAttempts);
    }

    [Fact]
    public void Check_AcceptsTheHashInAnyCase()
    {
        var pin = NewPin();

        Assert.Equal(PinCheckResult.Verified, pin.Check(RightHash.ToUpperInvariant(), Now));
    }

    [Fact]
    public void Check_WrongPin_IsCounted()
    {
        var pin = NewPin();

        Assert.Equal(PinCheckResult.Wrong, pin.Check(WrongHash, Now));

        Assert.Equal(1, pin.FailedAttempts);
        Assert.Null(pin.LockedUntil);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself, not its hash
    [InlineData("not a hash")]
    public void Check_AHashThatIsMissingOrMalformed_IsWrong_AndCounted(string? clientHash)
    {
        var pin = NewPin();

        Assert.Equal(PinCheckResult.Wrong, pin.Check(clientHash, Now));

        Assert.Equal(1, pin.FailedAttempts);
    }

    [Fact]
    public void Check_ARightPinResetsTheCounter()
    {
        var pin = NewPin();
        GuessWrong(pin, UserPin.MaxFailedAttempts - 1, Now);

        Assert.Equal(PinCheckResult.Verified, pin.Check(RightHash, Now));
        Assert.Equal(0, pin.FailedAttempts);

        GuessWrong(pin, UserPin.MaxFailedAttempts - 1, Now); // a fresh set of attempts: still not locked
        Assert.False(pin.IsLocked(Now));
    }

    // ---- lockout ----

    [Fact]
    public void Check_TheWrongAttemptThatReachesTheLimit_LocksThePinForFifteenMinutes()
    {
        var pin = NewPin();
        for (var i = 1; i < UserPin.MaxFailedAttempts; i++)
            Assert.Equal(PinCheckResult.Wrong, pin.Check(WrongHash, Now));

        var last = pin.Check(WrongHash, Now);

        Assert.Equal(PinCheckResult.Locked, last);
        Assert.Equal(UserPin.MaxFailedAttempts, pin.FailedAttempts);
        Assert.Equal(Now.AddMinutes(15), pin.LockedUntil);
        Assert.True(pin.IsLocked(Now));
        Assert.True(pin.IsLocked(Now.AddMinutes(15).AddTicks(-1)));
        Assert.False(pin.IsLocked(Now.AddMinutes(15)));
    }

    [Fact]
    public void Check_WhileLocked_EvenTheRightPinIsRefused_AndNothingIsCounted()
    {
        var pin = NewPin();
        GuessWrong(pin, UserPin.MaxFailedAttempts, Now);
        var lockedUntil = pin.LockedUntil;

        var right = pin.Check(RightHash, Now.AddMinutes(5));
        var wrong = pin.Check(WrongHash, Now.AddMinutes(5));

        Assert.Equal(PinCheckResult.Locked, right);
        Assert.Equal(PinCheckResult.Locked, wrong);
        Assert.Equal(UserPin.MaxFailedAttempts, pin.FailedAttempts);
        Assert.Equal(lockedUntil, pin.LockedUntil); // the lock is not extended by attempts made during it
    }

    [Fact]
    public void Check_WhenTheLockHasEnded_TheRightPinWorksAgain_AndClearsTheLock()
    {
        var pin = NewPin();
        GuessWrong(pin, UserPin.MaxFailedAttempts, Now);

        var result = pin.Check(RightHash, Now.AddMinutes(15));

        Assert.Equal(PinCheckResult.Verified, result);
        Assert.Equal(0, pin.FailedAttempts);
        Assert.Null(pin.LockedUntil);
    }

    [Fact]
    public void Check_WhenTheLockHasEnded_OneWrongAttemptLocksItAgain()
    {
        var pin = NewPin();
        GuessWrong(pin, UserPin.MaxFailedAttempts, Now);
        var later = Now.AddMinutes(15);

        var result = pin.Check(WrongHash, later);

        Assert.Equal(PinCheckResult.Locked, result); // only a right PIN or a new PIN resets the counter
        Assert.Equal(later.AddMinutes(15), pin.LockedUntil);
    }

    // ---- replacing ----

    [Fact]
    public void Replace_ChangesThePin_AndLiftsTheLockAndTheCounter()
    {
        var pin = NewPin();
        GuessWrong(pin, UserPin.MaxFailedAttempts, Now);
        var later = Now.AddMinutes(1);
        var newHash = Hash("9876");

        pin.Replace(newHash, later);

        Assert.Equal(later, pin.SetAt);
        Assert.Equal(0, pin.FailedAttempts);
        Assert.Null(pin.LockedUntil);
        Assert.False(pin.IsLocked(later));
        Assert.Equal(PinCheckResult.Wrong, pin.Check(RightHash, later)); // the old PIN is gone
        Assert.Equal(PinCheckResult.Verified, pin.Check(newHash, later));
    }

    [Fact]
    public void Replace_AHashThatIsNotASha256Hash_Throws_AndKeepsThePin()
    {
        var pin = NewPin();
        GuessWrong(pin, 2, Now);

        Assert.Throws<DomainException>(() => pin.Replace("short", Now.AddMinutes(1)));

        Assert.Equal(Now, pin.SetAt);
        Assert.Equal(2, pin.FailedAttempts);
        Assert.Equal(PinCheckResult.Verified, pin.Check(RightHash, Now));
    }

    // ---- shape ----

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF", true)]
    [InlineData("0123456789abcdef", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg", false)]
    [InlineData(" 123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsWellFormed_AcceptsExactly64HexadecimalCharacters(string? clientHash, bool expected)
    {
        Assert.Equal(expected, UserPin.IsWellFormed(clientHash));
    }
}

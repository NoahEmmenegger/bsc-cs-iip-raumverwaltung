using RoomManagement.Application.Authentication;

namespace RoomManagement.Application.Tests.Authentication;

public class Pbkdf2PasswordHasherTests
{
    // Few rounds, so that the tests do not wait; the default is checked once, below.
    private readonly Pbkdf2PasswordHasher _hasher = new(iterations: 10);

    [Fact]
    public void TheDefault_IsTheNumberOfRoundsThatOwaspRecommends()
    {
        var hash = new Pbkdf2PasswordHasher().Hash("correct horse");

        Assert.Equal(600_000, Pbkdf2PasswordHasher.DefaultIterations);
        Assert.StartsWith("pbkdf2-sha256$600000$", hash);
    }

    [Fact]
    public void AHash_StatesItsAlgorithmAndRounds_AndFitsTheColumn()
    {
        var hash = _hasher.Hash("correct horse");

        Assert.StartsWith("pbkdf2-sha256$10$", hash);
        Assert.Equal(4, hash.Split('$').Length);
        Assert.True(hash.Length <= RoomManagement.Domain.Authentication.UserCredential.PasswordHashMaxLength);
    }

    [Fact]
    public void AHash_DoesNotContainThePassword()
    {
        var hash = _hasher.Hash("correct horse");

        Assert.DoesNotContain("correct", hash);
        Assert.DoesNotContain("horse", hash);
    }

    [Fact]
    public void TheRightPassword_Verifies()
    {
        var hash = _hasher.Hash("correct horse");

        Assert.True(_hasher.Verify("correct horse", hash));
    }

    [Theory]
    [InlineData("correct hors")]
    [InlineData("correct horse ")]
    [InlineData(" correct horse")]
    [InlineData("Correct horse")]
    [InlineData("")]
    public void AnotherPassword_DoesNotVerify(string attempt)
    {
        var hash = _hasher.Hash("correct horse");

        Assert.False(_hasher.Verify(attempt, hash));
    }

    [Theory]
    [InlineData("pässwörd mit Umlauten")]
    [InlineData("密码密码密码密码")]
    [InlineData("🔑🔑🔑🔑🔑🔑🔑🔑")]
    [InlineData("          ")] // the hasher takes what it is given; the rules about passwords are those of registering
    public void AnyText_CanBeAPassword(string password)
    {
        var hash = _hasher.Hash(password);

        Assert.True(_hasher.Verify(password, hash));
        Assert.False(_hasher.Verify(password + "x", hash));
    }

    [Fact]
    public void AHash_IsSalted_SoThePasswordIsStoredDifferentlyEachTime()
    {
        var first = _hasher.Hash("correct horse");
        var second = _hasher.Hash("correct horse");

        Assert.NotEqual(first, second);
        Assert.True(_hasher.Verify("correct horse", first));
        Assert.True(_hasher.Verify("correct horse", second));
    }

    [Fact]
    public void AHash_IsCheckedWithTheRoundsItStates_WhateverTheHasherIsSetTo()
    {
        var old = new Pbkdf2PasswordHasher(iterations: 5).Hash("correct horse");
        var current = new Pbkdf2PasswordHasher(iterations: 50);

        // Raising the number of rounds later does not lock out the passwords that exist.
        Assert.True(current.Verify("correct horse", old));
        Assert.False(current.Verify("wrong horse", old));
    }

    [Fact]
    public void ALongPassword_Works()
    {
        var password = new string('x', 128);
        var hash = _hasher.Hash(password);

        Assert.True(_hasher.Verify(password, hash));
        Assert.False(_hasher.Verify(password[..127], hash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("pbkdf2-sha256$10$AAAA")] // a part is missing
    [InlineData("pbkdf2-sha256$10$AAAA$AAAA$AAAA")] // a part too many
    [InlineData("other-algorithm$10$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$ten$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$-5$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$10$!!!!$AAAA")] // salt is not Base64
    [InlineData("pbkdf2-sha256$10$AAAA$!!!!")] // hash is not Base64
    [InlineData("pbkdf2-sha256$10$AAAA$")] // empty hash
    public void AStoredValueThatCannotBeRead_NeverMatches(string stored)
    {
        Assert.False(_hasher.Verify("correct horse", stored));
        Assert.False(_hasher.Verify("", stored));
    }

    [Fact]
    public void WithoutAHash_NothingMatches_WhateverThePassword()
    {
        Assert.False(_hasher.Verify("correct horse", null));
        Assert.False(_hasher.Verify("", null));
    }

    [Fact]
    public void NoRounds_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Pbkdf2PasswordHasher(iterations: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Pbkdf2PasswordHasher(iterations: -1));
    }

    [Fact]
    public void NullPasswords_AreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => _hasher.Hash(null!));
        Assert.Throws<ArgumentNullException>(() => _hasher.Verify(null!, "pbkdf2-sha256$10$AAAA$AAAA"));
    }
}

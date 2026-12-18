using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Authentication;

public class OneTimeCodeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    private static OneTimeCode Issue(out string code) => OneTimeCode.Issue(UserId, Now, out code);

    /// <summary>A well-formed code that is not <paramref name="code"/>.</summary>
    private static string WrongCodeFor(string code) => code == "000000" ? "000001" : "000000";

    // ---- issue ----

    [Fact]
    public void Issue_SetsPropertiesAndStartsUnused()
    {
        var oneTimeCode = Issue(out _);

        Assert.NotEqual(Guid.Empty, oneTimeCode.Id);
        Assert.Equal(UserId, oneTimeCode.UserId);
        Assert.Equal(Now, oneTimeCode.CreatedAt);
        Assert.Equal(Now + OneTimeCode.ValidFor, oneTimeCode.ExpiresAt);
        Assert.Null(oneTimeCode.UsedAt);
        Assert.Equal(0, oneTimeCode.FailedAttempts);
    }

    [Fact]
    public void Issue_ReturnsACodeOfSixDigits()
    {
        for (var i = 0; i < 200; i++)
        {
            Issue(out var code);

            Assert.Equal(OneTimeCode.CodeLength, code.Length);
            Assert.True(OneTimeCode.IsWellFormed(code), code);
        }
    }

    [Fact]
    public void Issue_UsesDifferentCodes()
    {
        var codes = Enumerable.Range(0, 50).Select(_ => { Issue(out var code); return code; }).ToHashSet();

        Assert.True(codes.Count > 40, "50 random 6-digit codes should hardly ever repeat.");
    }

    [Fact]
    public void Issue_DoesNotKeepTheCodeInClearText()
    {
        var oneTimeCode = Issue(out var code);

        Assert.DoesNotContain(code, oneTimeCode.CodeHash);
        Assert.Equal(OneTimeCode.CodeHashLength, oneTimeCode.CodeHash.Length);
    }

    [Fact]
    public void Issue_ConvertsTheTimeToUtc()
    {
        var oneTimeCode = OneTimeCode.Issue(UserId, new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(1)), out _);

        Assert.Equal(TimeSpan.Zero, oneTimeCode.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, oneTimeCode.ExpiresAt.Offset);
        Assert.Equal(Now, oneTimeCode.CreatedAt);
    }

    [Fact]
    public void Issue_EmptyUserId_Throws()
    {
        Assert.Throws<DomainException>(() => OneTimeCode.Issue(Guid.Empty, Now, out _));
    }

    // ---- redeem ----

    [Fact]
    public void TryRedeem_RightCode_UsesTheCodeUp()
    {
        var oneTimeCode = Issue(out var code);
        var later = Now.AddSeconds(10);

        var redeemed = oneTimeCode.TryRedeem(code, later);

        Assert.True(redeemed);
        Assert.Equal(later, oneTimeCode.UsedAt);
        Assert.Equal(0, oneTimeCode.FailedAttempts);
        Assert.False(oneTimeCode.IsRedeemable(later));
    }

    [Fact]
    public void TryRedeem_RightCodeTwice_WorksOnlyTheFirstTime()
    {
        var oneTimeCode = Issue(out var code);

        Assert.True(oneTimeCode.TryRedeem(code, Now));
        Assert.False(oneTimeCode.TryRedeem(code, Now));
        Assert.Equal(0, oneTimeCode.FailedAttempts); // refusing a used code is not a wrong guess
    }

    [Fact]
    public void TryRedeem_WrongCode_IsRefusedAndCounted_AndTheRightCodeStillWorks()
    {
        var oneTimeCode = Issue(out var code);

        Assert.False(oneTimeCode.TryRedeem(WrongCodeFor(code), Now));

        Assert.Equal(1, oneTimeCode.FailedAttempts);
        Assert.Null(oneTimeCode.UsedAt);
        Assert.True(oneTimeCode.TryRedeem(code, Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12 456")]
    [InlineData("abcdef")]
    [InlineData("١٢٣٤٥٦")] // Arabic-Indic digits are digits for char.IsDigit, but not for a code
    public void TryRedeem_MalformedCode_IsRefusedAndCounted(string? malformed)
    {
        var oneTimeCode = Issue(out _);

        Assert.False(oneTimeCode.TryRedeem(malformed, Now));

        Assert.Equal(1, oneTimeCode.FailedAttempts);
    }

    [Fact]
    public void TryRedeem_AfterTooManyWrongGuesses_IsLocked_EvenForTheRightCode()
    {
        var oneTimeCode = Issue(out var code);
        var wrong = WrongCodeFor(code);

        for (var i = 0; i < OneTimeCode.MaxFailedAttempts; i++)
            Assert.False(oneTimeCode.TryRedeem(wrong, Now));

        Assert.Equal(OneTimeCode.MaxFailedAttempts, oneTimeCode.FailedAttempts);
        Assert.False(oneTimeCode.IsRedeemable(Now));
        Assert.False(oneTimeCode.TryRedeem(code, Now));
        Assert.Null(oneTimeCode.UsedAt);
        Assert.Equal(OneTimeCode.MaxFailedAttempts, oneTimeCode.FailedAttempts); // a locked code stops counting
    }

    [Fact]
    public void TryRedeem_LastAllowedGuess_StillWorks()
    {
        var oneTimeCode = Issue(out var code);
        var wrong = WrongCodeFor(code);

        for (var i = 0; i < OneTimeCode.MaxFailedAttempts - 1; i++)
            oneTimeCode.TryRedeem(wrong, Now);

        Assert.True(oneTimeCode.TryRedeem(code, Now));
    }

    // ---- time ----

    [Fact]
    public void TryRedeem_UntilTheLastMomentBeforeExpiry_Works()
    {
        var oneTimeCode = Issue(out var code);

        Assert.True(oneTimeCode.TryRedeem(code, oneTimeCode.ExpiresAt.AddTicks(-1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3600)]
    public void TryRedeem_AtOrAfterExpiry_IsRefused_EvenForTheRightCode(int secondsAfterExpiry)
    {
        var oneTimeCode = Issue(out var code);
        var late = oneTimeCode.ExpiresAt.AddSeconds(secondsAfterExpiry);

        Assert.False(oneTimeCode.IsRedeemable(late));
        Assert.False(oneTimeCode.TryRedeem(code, late));
        Assert.Null(oneTimeCode.UsedAt);
        Assert.Equal(0, oneTimeCode.FailedAttempts); // an expired code does not count guesses either
    }

    // ---- reissue ----

    [Fact]
    public void Reissue_ReplacesTheCode_TheOldOneStopsWorking()
    {
        var oneTimeCode = Issue(out var oldCode);
        var id = oneTimeCode.Id;
        var later = Now.AddSeconds(30);

        string newCode;
        do
        {
            oneTimeCode.Reissue(later, out newCode);
        }
        while (newCode == oldCode); // a random code can repeat; the old one is only "wrong" if it differs

        Assert.Equal(id, oneTimeCode.Id);
        Assert.Equal(UserId, oneTimeCode.UserId);
        Assert.Equal(later, oneTimeCode.CreatedAt);
        Assert.Equal(later + OneTimeCode.ValidFor, oneTimeCode.ExpiresAt);
        Assert.False(oneTimeCode.TryRedeem(oldCode, later));
        Assert.True(oneTimeCode.TryRedeem(newCode, later));
    }

    [Fact]
    public void Reissue_AfterUseOrLockOut_MakesTheCodeUsableAgain()
    {
        var oneTimeCode = Issue(out var code);
        oneTimeCode.TryRedeem(code, Now);
        Assert.False(oneTimeCode.IsRedeemable(Now));

        oneTimeCode.Reissue(Now, out var newCode);

        Assert.Null(oneTimeCode.UsedAt);
        Assert.Equal(0, oneTimeCode.FailedAttempts);
        Assert.True(oneTimeCode.TryRedeem(newCode, Now));

        oneTimeCode.Reissue(Now, out var lastCode);
        for (var i = 0; i < OneTimeCode.MaxFailedAttempts; i++)
            oneTimeCode.TryRedeem(WrongCodeFor(lastCode), Now);
        Assert.False(oneTimeCode.IsRedeemable(Now));

        oneTimeCode.Reissue(Now, out var afterLockOut);

        Assert.Equal(0, oneTimeCode.FailedAttempts);
        Assert.True(oneTimeCode.TryRedeem(afterLockOut, Now));
    }

    // ---- shape ----

    [Theory]
    [InlineData("000000", true)]
    [InlineData("123456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData(" 12345", false)]
    [InlineData("12345a", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsWellFormed_AcceptsExactlySixAsciiDigits(string? code, bool expected)
    {
        Assert.Equal(expected, OneTimeCode.IsWellFormed(code));
    }
}

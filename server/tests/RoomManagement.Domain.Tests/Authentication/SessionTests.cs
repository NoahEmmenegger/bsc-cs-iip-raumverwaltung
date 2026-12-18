using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Authentication;

public class SessionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void Start_SetsTheUserAndLastsSevenDays()
    {
        var session = Session.Start(UserId, Now, out _);

        Assert.Equal(UserId, session.UserId);
        Assert.Equal(Now, session.CreatedAt);
        Assert.Equal(Now.AddDays(7), session.ExpiresAt);
    }

    [Fact]
    public void Start_ConvertsTheTimesToUtc()
    {
        var session = Session.Start(UserId, new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(1)), out _);

        Assert.Equal(TimeSpan.Zero, session.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, session.ExpiresAt.Offset);
        Assert.Equal(Now, session.CreatedAt);
    }

    [Fact]
    public void Start_EmptyUserId_Throws()
    {
        Assert.Throws<DomainException>(() => Session.Start(Guid.Empty, Now, out _));
    }

    [Fact]
    public void TheToken_HasTheShapeOfAToken_AndOnlyItsHashIsKept()
    {
        var session = Session.Start(UserId, Now, out var token);

        Assert.True(Session.IsWellFormedToken(token));
        Assert.Equal(Session.TokenLength, token.Length);
        Assert.Equal(Session.HashToken(token), session.TokenHash);
        Assert.Equal(Session.TokenHashLength, session.TokenHash.Length);
        Assert.DoesNotContain(token, session.TokenHash);
        Assert.True(session.TokenHash.All(char.IsAsciiHexDigitLower));
    }

    [Fact]
    public void TheToken_IsSafeInACookie()
    {
        Session.Start(UserId, Now, out var token);

        // Letters, digits, '-' and '_' only: nothing a cookie or a URL has to escape.
        Assert.All(token, c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
    }

    [Fact]
    public void EveryToken_IsDifferent()
    {
        var tokens = Enumerable.Range(0, 200)
            .Select(_ =>
            {
                Session.Start(UserId, Now, out var token);
                return token;
            })
            .ToList();

        Assert.Equal(tokens.Count, tokens.Distinct().Count());
    }

    [Fact]
    public void HashToken_IsTheSameEveryTime_AndDiffersFromToken()
    {
        Session.Start(UserId, Now, out var token);

        Assert.Equal(Session.HashToken(token), Session.HashToken(token));
        Assert.NotEqual(Session.HashToken(token), Session.HashToken(token + "x"));
    }

    public static TheoryData<string?> NotTokens => new()
    {
        null,
        "",
        "short",
        new string('a', Session.TokenLength - 1),
        new string('a', Session.TokenLength + 1),
        new string('a', Session.TokenLength - 1) + "+", // right length, but '+' is not in the alphabet
        new string('a', Session.TokenLength - 1) + " ",
        new string('a', Session.TokenLength - 1) + "=",
        new string('a', Session.TokenLength - 1) + ";",
    };

    [Theory]
    [MemberData(nameof(NotTokens))]
    public void IsWellFormedToken_RefusesWhatCannotBeAToken(string? text)
    {
        Assert.False(Session.IsWellFormedToken(text));
    }

    [Fact]
    public void ASession_IsOverAtTheMomentItExpires()
    {
        var session = Session.Start(UserId, Now, out _);

        Assert.False(session.IsExpired(Now));
        Assert.False(session.IsExpired(session.ExpiresAt.AddTicks(-1)));
        Assert.True(session.IsExpired(session.ExpiresAt));
        Assert.True(session.IsExpired(session.ExpiresAt.AddDays(1)));
    }
}

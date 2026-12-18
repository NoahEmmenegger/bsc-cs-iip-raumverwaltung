using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Domain.Tests.Authentication;

public class ReaderApiKeyTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly ReaderId Reader = ReaderId.Create("3f2a9c1e-7b4d-4e8a-9c0f-1a2b3c4d5e6f");

    [Fact]
    public void Issue_StoresOnlyTheHashOfTheKey()
    {
        var apiKey = ReaderApiKey.Issue(Reader, Now, out var key);

        Assert.True(ReaderApiKey.IsWellFormedKey(key));
        Assert.Equal(ReaderApiKey.HashKey(key), apiKey.KeyHash);
        Assert.Equal(ReaderApiKey.KeyHashLength, apiKey.KeyHash.Length);
        Assert.DoesNotContain(key, apiKey.KeyHash);
        Assert.Equal(Reader, apiKey.ReaderId);
        Assert.Equal(Now, apiKey.CreatedAt);
    }

    [Fact]
    public void Renew_ReplacesTheKey()
    {
        var apiKey = ReaderApiKey.Issue(Reader, Now, out var first);

        apiKey.Renew(Now.AddHours(1), out var second);

        Assert.NotEqual(first, second);
        Assert.Equal(ReaderApiKey.HashKey(second), apiKey.KeyHash);
        Assert.Equal(Now.AddHours(1), apiKey.CreatedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    public void IsWellFormedKey_RefusesWhatCannotBeAKey(string? key)
    {
        Assert.False(ReaderApiKey.IsWellFormedKey(key));
    }
}

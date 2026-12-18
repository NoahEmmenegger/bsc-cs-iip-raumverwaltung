using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Tests.Terminals;

public class HmacTerminalTicketServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly ReaderId Reader = ReaderId.Create("reader-1");

    private static byte[] Key(int seed) => Enumerable.Range(0, 32).Select(i => (byte)(i + seed)).ToArray();

    private readonly HmacTerminalTicketService _service = new(Key(1));

    [Fact]
    public void Issue_GivesATicketThatIsValidForTheUserAtTheReader()
    {
        var ticket = _service.Issue(UserId, Reader, Now);

        Assert.True(_service.IsValid(ticket.Value, UserId, Reader, Now));
        Assert.Equal(Now.AddMinutes(2), ticket.ExpiresAt);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(119, true)]
    [InlineData(120, false)] // the moment it expires
    [InlineData(121, false)]
    [InlineData(3600, false)]
    public void ATicket_IsValidForTwoMinutes(int secondsLater, bool expected)
    {
        var ticket = _service.Issue(UserId, Reader, Now);

        Assert.Equal(expected, _service.IsValid(ticket.Value, UserId, Reader, Now.AddSeconds(secondsLater)));
    }

    [Fact]
    public void ATicket_IsOnlyValidForTheUserItWasIssuedFor()
    {
        var ticket = _service.Issue(UserId, Reader, Now);

        Assert.False(_service.IsValid(ticket.Value, Guid.NewGuid(), Reader, Now));
    }

    [Fact]
    public void ATicket_IsOnlyValidAtTheReaderItWasIssuedFor()
    {
        var ticket = _service.Issue(UserId, Reader, Now);

        Assert.False(_service.IsValid(ticket.Value, UserId, ReaderId.Create("reader-2"), Now));
    }

    [Fact]
    public void ATicket_SignedWithAnotherKey_IsRefused()
    {
        var ticket = new HmacTerminalTicketService(Key(2)).Issue(UserId, Reader, Now);

        Assert.False(_service.IsValid(ticket.Value, UserId, Reader, Now));
    }

    [Fact]
    public void TwoServicesWithTheSameKey_AcceptEachOthersTickets()
    {
        var ticket = new HmacTerminalTicketService(Key(1)).Issue(UserId, Reader, Now);

        Assert.True(_service.IsValid(ticket.Value, UserId, Reader, Now));
    }

    [Fact]
    public void ALaterExpiry_CannotBeWrittenIntoATicket()
    {
        var ticket = _service.Issue(UserId, Reader, Now);
        var parts = ticket.Value.Split('.');
        var extended = $"{long.Parse(parts[0]) + 3600}.{parts[1]}";

        Assert.False(_service.IsValid(extended, UserId, Reader, Now.AddMinutes(30)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("abc")]
    [InlineData("123")]
    [InlineData("123.")]
    [InlineData(".abc")]
    [InlineData("1.2.3")]
    [InlineData("abc.def")]
    [InlineData("-5.AAAA")]
    [InlineData("+5.AAAA")]
    [InlineData("99999999999999999999.AAAA")] // not a number that fits
    public void Garbage_IsNotATicket(string? garbage)
    {
        Assert.False(_service.IsValid(garbage, UserId, Reader, Now));
    }

    [Theory]
    [InlineData("AAAA")] // far too short for a signature
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")] // not Base64
    public void AFutureExpiryWithoutARealSignature_IsRefused(string signature)
    {
        var expires = Now.AddHours(1).ToUnixTimeSeconds();

        Assert.False(_service.IsValid($"{expires}.{signature}", UserId, Reader, Now));
    }

    // ---- the key ----

    [Fact]
    public void AKeyThatIsTooShort_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new HmacTerminalTicketService(new byte[HmacTerminalTicketService.MinKeyLength - 1]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void WithoutAConfiguredKey_EachServiceMakesItsOwnRandomOne(string? configuredKey)
    {
        var first = HmacTerminalTicketService.FromKey(configuredKey);
        var second = HmacTerminalTicketService.FromKey(configuredKey);

        var ticket = first.Issue(UserId, Reader, Now);

        Assert.True(first.IsValid(ticket.Value, UserId, Reader, Now));
        Assert.False(second.IsValid(ticket.Value, UserId, Reader, Now));
    }

    [Fact]
    public void WithAConfiguredKey_EveryServiceUsesIt()
    {
        var key = new string('k', 40);
        var ticket = HmacTerminalTicketService.FromKey(key).Issue(UserId, Reader, Now);

        Assert.True(HmacTerminalTicketService.FromKey(key).IsValid(ticket.Value, UserId, Reader, Now));
    }

    [Fact]
    public void AConfiguredKeyThatIsTooShort_IsRefusedWithAMessageThatNamesTheSetting()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => HmacTerminalTicketService.FromKey("too-short"));

        Assert.Contains("Terminal:TicketKey", exception.Message);
    }
}

using RoomManagement.Domain.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Domain.Tests.Users;

public class CardIdTests
{
    [Fact]
    public void Create_TrimsAndLowercases()
    {
        var id = CardId.Create("  04A2-245B_X ");

        Assert.Equal("04a2-245b_x", id.Value);
        Assert.Equal("04a2-245b_x", id.ToString());
    }

    [Fact]
    public void Equality_IsCaseInsensitiveBecauseOfNormalization()
    {
        Assert.Equal(CardId.Create("04A2245B"), CardId.Create("04a2245b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("04:a2:24:5b")]
    [InlineData("card/1")]
    [InlineData("card.1")]
    [InlineData("kärte")]
    public void Create_Invalid_Throws(string? value)
    {
        Assert.Throws<DomainException>(() => CardId.Create(value));
    }

    [Fact]
    public void TryCreate_Valid_ReturnsNormalizedIdWithoutError()
    {
        Assert.True(CardId.TryCreate(" 04A2245B ", out var id, out var error));

        Assert.Equal("04a2245b", id.Value);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("has space")]
    public void TryCreate_Invalid_ReturnsFalseWithErrorMessage(string? value)
    {
        Assert.False(CardId.TryCreate(value, out var id, out var error));

        Assert.Null(id);
        Assert.StartsWith("Card id", error);
    }

    [Fact]
    public void Create_AtMaxLength_Succeeds_AndAboveThrows()
    {
        Assert.Equal(CardId.MaxLength, CardId.Create(new string('a', CardId.MaxLength)).Value.Length);
        Assert.Throws<DomainException>(() => CardId.Create(new string('a', CardId.MaxLength + 1)));
    }
}

using RoomManagement.Application.Users;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Users;

public class UserValidatorTests
{
    private readonly CreateUserRequestValidator _create = new();
    private readonly UpdateUserRequestValidator _update = new();
    private readonly AssignCardRequestValidator _assignCard = new();

    [Fact]
    public void Create_ValidRequest_IsValid()
    {
        Assert.True(_create.Validate(new CreateUserRequest("jan@example.com", "Jan", UserRole.Member)).IsValid);
    }

    [Fact]
    public void Create_ValidCardId_IsValid()
    {
        Assert.True(_create.Validate(new CreateUserRequest("jan@example.com", "Jan", UserRole.Member, " 04A2245B ")).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("card/1")]
    public void Create_InvalidCardId_IsReportedWithTheDomainMessage(string cardId)
    {
        var result = _create.Validate(new CreateUserRequest("jan@example.com", "Jan", UserRole.Member, cardId));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(CreateUserRequest.CardId), error.PropertyName);
        Assert.StartsWith("Card id", error.ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nope")]
    [InlineData("jan@@example.com")]
    public void Create_InvalidEmail_IsInvalid(string email)
    {
        var result = _create.Validate(new CreateUserRequest(email, "Jan", UserRole.Member));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateUserRequest.Email));
    }

    [Fact]
    public void Create_TooLongFields_AreInvalid()
    {
        var result = _create.Validate(new CreateUserRequest(
            new string('a', User.MaxEmailLength) + "@example.com",
            new string('x', User.MaxDisplayNameLength + 1),
            UserRole.Member));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateUserRequest.Email));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CreateUserRequest.DisplayName));
    }

    [Fact]
    public void Update_EmptyDisplayNameOrUndefinedRole_IsInvalid()
    {
        var result = _update.Validate(new UpdateUserRequest("", (UserRole)7));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateUserRequest.DisplayName));
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateUserRequest.Role));
    }

    [Fact]
    public void Update_ValidRequest_IsValid()
    {
        Assert.True(_update.Validate(new UpdateUserRequest("Jan", UserRole.Admin)).IsValid);
    }

    [Fact]
    public void AssignCard_ValidCardId_IsValid()
    {
        Assert.True(_assignCard.Validate(new AssignCardRequest("04a2245b")).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("has space")]
    [InlineData("card/1")]
    public void AssignCard_InvalidCardId_IsReportedWithTheDomainMessage(string cardId)
    {
        var result = _assignCard.Validate(new AssignCardRequest(cardId));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(AssignCardRequest.CardId), error.PropertyName);
        Assert.StartsWith("Card id", error.ErrorMessage);
    }
}

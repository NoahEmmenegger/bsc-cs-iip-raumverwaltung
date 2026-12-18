using System.Net;
using System.Net.Http.Json;
using System.Text;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class UserEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string UsersUrl = $"{ApiRoot}/users";

    private Task<HttpResponseMessage> PostUserAsync(object body) => Client.PostAsJsonAsync(UsersUrl, body, Json);

    private Task<HttpResponseMessage> PutCardAsync(Guid userId, string cardId) =>
        Client.PutAsJsonAsync($"{UsersUrl}/{userId}/card", new { cardId }, Json);

    private async Task<UserDto> GetUserAsync(Guid id) => await ReadAsync<UserDto>(await Client.GetAsync($"{UsersUrl}/{id}"));

    private async Task<UserDto[]> ManagedUsersAsync(string query = "") =>
        (await ReadAsync<List<UserDto>>(await Client.GetAsync($"{UsersUrl}{query}")))
        .Where(user => user.Email != FixtureAdminEmail).ToArray();

    // ---- create ----

    [Fact]
    public async Task Create_ReturnsCreatedWithLocation_AndTheUserCanBeFetched()
    {
        var response = await PostUserAsync(new { email = "Jan.Walker@Example.COM", displayName = " Jan Walker ", role = "Admin" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<UserDto>(response);
        Assert.Equal("jan.walker@example.com", created.Email);
        Assert.Equal("Jan Walker", created.DisplayName);
        Assert.Equal(UserRole.Admin, created.Role);
        Assert.True(created.IsActive);
        Assert.EndsWith($"{UsersUrl}/{created.Id}", response.Headers.Location!.ToString());

        var fetched = await ReadAsync<UserDto>(await Client.GetAsync(response.Headers.Location));
        Assert.Equal(created, fetched);
    }

    [Fact]
    public async Task Create_WritesEnumsAsNamesAndPropertiesInCamelCase()
    {
        var response = await PostUserAsync(new { email = "jan@example.com", displayName = "Jan", role = "Member" });

        var json = await response.Content.ReadAsStringAsync();

        Assert.Contains("\"role\":\"Member\"", json);
        Assert.Contains("\"displayName\":\"Jan\"", json);
        Assert.Contains("\"isActive\":true", json);
        Assert.Contains("\"cardId\":null", json); // a user without a card says so, instead of leaving the property out
    }

    [Fact]
    public async Task Create_WithCard_StoresTheNormalizedCard()
    {
        var response = await PostUserAsync(new { email = "jan@example.com", displayName = "Jan", role = "Member", cardId = " 04A2245B " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<UserDto>(response);
        Assert.Equal("04a2245b", created.CardId);
        Assert.Equal(created, await GetUserAsync(created.Id));
    }

    [Fact]
    public async Task Create_WithNullCard_CreatesAUserWithoutCard()
    {
        var response = await PostUserAsync(new { email = "jan@example.com", displayName = "Jan", role = "Member", cardId = (string?)null });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null((await ReadAsync<UserDto>(response)).CardId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    public async Task Create_InvalidCard_ReturnsValidationProblem_AndCreatesNoUser(string cardId)
    {
        var response = await PostUserAsync(new { email = "jan@example.com", displayName = "Jan", role = "Member", cardId });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("cardId", problem.Errors.Keys);
        Assert.Empty(await ManagedUsersAsync());
    }

    [Fact]
    public async Task Create_CardOfAnotherUser_ReturnsConflictNamingThatUser_AndCreatesNoUser()
    {
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        await AssignCardAsync(anna.Id, "04a2245b");

        var response = await PostUserAsync(new { email = "jan@example.com", displayName = "Jan", role = "Member", cardId = "04A2245B" });

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "card_in_use");
        Assert.Contains("Anna", problem.Detail);
        Assert.Equal(["Anna"], (await ManagedUsersAsync()).Select(u => u.DisplayName));
    }

    [Fact]
    public async Task Create_InvalidBody_ReturnsValidationProblemWithCamelCaseFieldNames()
    {
        var response = await PostUserAsync(new { email = "not-an-email", displayName = "", role = "Member" });

        var problem = await AssertValidationProblemAsync(response);

        Assert.Contains("email", problem.Errors.Keys);
        Assert.Contains("displayName", problem.Errors.Keys);
        Assert.DoesNotContain("role", problem.Errors.Keys);
    }

    [Fact]
    public async Task Create_DuplicateEmailIgnoringCase_ReturnsConflict()
    {
        await CreateUserAsync("jan@example.com");

        var response = await PostUserAsync(new { email = "JAN@example.com", displayName = "Other", role = "Member" });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "user_email_taken");
    }

    [Theory]
    [InlineData("""{ "email": "jan@example.com", "displayName": "Jan", "role": "Boss" }""")] // unknown role name
    [InlineData("""{ "email": "jan@example.com", "displayName": "Jan", "role": 1 }""")] // numbers are not accepted
    [InlineData("""{ "email": "jan@example.com", "displayName": "Jan" }""")] // a property is missing
    [InlineData("""{ "email": "jan@example.com", "displayName": "Jan", "role": "Member", "cardId": 123 }""")] // the card id is text
    [InlineData("""{ "email": "jan@example.com", "displayName": "Jan", "role": "Member" """)] // truncated JSON
    [InlineData("not json at all")]
    public async Task Create_UnreadableBody_ReturnsBadRequestProblem(string body)
    {
        var response = await Client.PostAsync(UsersUrl, new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task Create_WithoutBody_ReturnsBadRequestProblem()
    {
        var response = await Client.PostAsync(UsersUrl, content: null);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
    }

    [Fact]
    public async Task Create_ErrorMessagesForMissingProperties_NameTheProperty()
    {
        var response = await Client.PostAsync(
            UsersUrl, new StringContent("""{ "email": "jan@example.com", "displayName": "Jan" }""", Encoding.UTF8, "application/json"));

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);

        Assert.Contains("role", problem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    // ---- get ----

    [Fact]
    public async Task Get_UnknownId_ReturnsNotFoundProblem()
    {
        var response = await Client.GetAsync($"{UsersUrl}/{Guid.NewGuid()}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    [Fact]
    public async Task Get_IdThatIsNotAGuid_ReturnsNotFoundProblem()
    {
        var response = await Client.GetAsync($"{UsersUrl}/not-a-guid");

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    // ---- list ----

    [Fact]
    public async Task List_ReturnsUsersOrderedByDisplayName_AndAppliesFilters()
    {
        await CreateUserAsync("carl@example.com", "Carl", "Admin");
        await CreateUserAsync("anna@example.com", "Anna", "Member");
        var bob = await CreateUserAsync("bob@example.com", "Bob", "Admin");
        await Client.DeleteAsync($"{UsersUrl}/{bob.Id}");

        async Task<string[]> Names(string query) =>
            (await ManagedUsersAsync(query)).Select(u => u.DisplayName).ToArray();

        Assert.Equal(["Anna", "Bob", "Carl"], await Names(""));
        Assert.Equal(["Anna", "Carl"], await Names("?activeOnly=true"));
        Assert.Equal(["Bob", "Carl"], await Names("?role=Admin"));
        Assert.Equal(["Carl"], await Names("?activeOnly=true&role=Admin"));
    }

    [Fact]
    public async Task List_ShowsTheCardOfEachUser()
    {
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        await CreateUserAsync("bob@example.com", "Bob");
        await AssignCardAsync(anna.Id, "04a2245b");

        var users = await ManagedUsersAsync();

        Assert.Equal(["04a2245b", null], users.Select(u => u.CardId));
    }

    [Fact]
    public async Task List_WithoutMembers_ReturnsAnEmptyArray()
    {
        var response = await Client.GetAsync($"{UsersUrl}?role=Member");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task List_UnknownRole_ReturnsBadRequestProblem()
    {
        var response = await Client.GetAsync($"{UsersUrl}?role=Boss");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    // ---- update ----

    [Fact]
    public async Task Update_ReplacesDisplayNameAndRole()
    {
        var user = await CreateUserAsync(role: "Member");

        var response = await Client.PutAsJsonAsync($"{UsersUrl}/{user.Id}", new { displayName = "Jan W.", role = "Admin" }, Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadAsync<UserDto>(response);
        Assert.Equal("Jan W.", updated.DisplayName);
        Assert.Equal(UserRole.Admin, updated.Role);
        Assert.Equal(user.Email, updated.Email);
        Assert.Equal(updated, await ReadAsync<UserDto>(await Client.GetAsync($"{UsersUrl}/{user.Id}")));
    }

    [Fact]
    public async Task Update_KeepsTheCard()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var response = await Client.PutAsJsonAsync($"{UsersUrl}/{user.Id}", new { displayName = "Jan W.", role = "Admin" }, Json);

        Assert.Equal("04a2245b", (await ReadAsync<UserDto>(response)).CardId);
        Assert.Equal("04a2245b", (await GetUserAsync(user.Id)).CardId);
    }

    [Fact]
    public async Task Update_InvalidBody_ReturnsValidationProblem()
    {
        var user = await CreateUserAsync();

        var response = await Client.PutAsJsonAsync($"{UsersUrl}/{user.Id}", new { displayName = " ", role = "Member" }, Json);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("displayName", problem.Errors.Keys);
    }

    [Fact]
    public async Task Update_WithoutRole_IsRejected_InsteadOfSilentlyChangingTheRole()
    {
        var admin = await CreateUserAsync(role: "Admin");

        var response = await Client.PutAsJsonAsync($"{UsersUrl}/{admin.Id}", new { displayName = "Jan" }, Json);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
        Assert.Equal(UserRole.Admin, (await ReadAsync<UserDto>(await Client.GetAsync($"{UsersUrl}/{admin.Id}"))).Role);
    }

    [Fact]
    public async Task Update_UnknownId_ReturnsNotFoundProblem()
    {
        var response = await Client.PutAsJsonAsync($"{UsersUrl}/{Guid.NewGuid()}", new { displayName = "Jan", role = "Member" }, Json);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    // ---- deactivate ----

    [Fact]
    public async Task Deactivate_ReturnsNoContent_AndKeepsTheUserAsInactive()
    {
        var user = await CreateUserAsync();

        var response = await Client.DeleteAsync($"{UsersUrl}/{user.Id}");
        var again = await Client.DeleteAsync($"{UsersUrl}/{user.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.False((await ReadAsync<UserDto>(await Client.GetAsync($"{UsersUrl}/{user.Id}"))).IsActive);
    }

    [Fact]
    public async Task Deactivate_UnknownId_ReturnsNotFoundProblem()
    {
        var response = await Client.DeleteAsync($"{UsersUrl}/{Guid.NewGuid()}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    [Fact]
    public async Task Deactivate_KeepsTheCard_UntilItIsRemoved()
    {
        var leaver = await CreateUserAsync("leaver@example.com", "Leaver");
        var newcomer = await CreateUserAsync("newcomer@example.com", "Newcomer");
        await AssignCardAsync(leaver.Id, "04a2245b");
        await DeactivateAsync("users", leaver.Id);

        Assert.Equal("04a2245b", (await GetUserAsync(leaver.Id)).CardId);
        await AssertProblemAsync(await PutCardAsync(newcomer.Id, "04a2245b"), HttpStatusCode.Conflict, "card_in_use");

        await Client.DeleteAsync($"{UsersUrl}/{leaver.Id}/card");
        await AssignCardAsync(newcomer.Id, "04a2245b");

        Assert.Equal("04a2245b", (await GetUserAsync(newcomer.Id)).CardId);
    }

    // ---- card ----

    [Fact]
    public async Task AssignCard_StoresTheNormalizedCard()
    {
        var user = await CreateUserAsync();

        var response = await PutCardAsync(user.Id, " 04A2245B ");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("04a2245b", (await GetUserAsync(user.Id)).CardId);
    }

    [Fact]
    public async Task AssignCard_ReplacesTheCurrentCard()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "old-card");

        await AssignCardAsync(user.Id, "new-card");

        Assert.Equal("new-card", (await GetUserAsync(user.Id)).CardId);
    }

    [Fact]
    public async Task AssignCard_SameCardAgain_Succeeds()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var response = await PutCardAsync(user.Id, "04A2245B");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task AssignCard_CardOfAnotherUser_ReturnsConflictNamingThatUser()
    {
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        await AssignCardAsync(anna.Id, "04a2245b");
        var jan = await CreateUserAsync("jan@example.com", "Jan");

        var response = await PutCardAsync(jan.Id, "04a2245b");

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "card_in_use");
        Assert.Contains("Anna", problem.Detail);
        Assert.Null((await GetUserAsync(jan.Id)).CardId);
        Assert.Equal("04a2245b", (await GetUserAsync(anna.Id)).CardId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    public async Task AssignCard_InvalidCardId_ReturnsValidationProblem(string cardId)
    {
        var user = await CreateUserAsync();

        var response = await PutCardAsync(user.Id, cardId);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("cardId", problem.Errors.Keys);
    }

    [Fact]
    public async Task AssignCard_WithoutCardId_ReturnsBadRequestProblem()
    {
        var user = await CreateUserAsync();

        var response = await Client.PutAsync($"{UsersUrl}/{user.Id}/card", new StringContent("{}", Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task AssignCard_UnknownUser_ReturnsNotFoundProblem()
    {
        var response = await PutCardAsync(Guid.NewGuid(), "04a2245b");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    [Fact]
    public async Task AssignCard_TheSameCardToTwoUsersAtOnce_GivesItToExactlyOne()
    {
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        var jan = await CreateUserAsync("jan@example.com", "Jan");

        var responses = await Task.WhenAll(PutCardAsync(anna.Id, "04a2245b"), PutCardAsync(jan.Id, "04a2245b"));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
        var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(loser, HttpStatusCode.Conflict, "card_in_use");
        var holders = (await ReadAsync<List<UserDto>>(await Client.GetAsync(UsersUrl))).Count(u => u.CardId == "04a2245b");
        Assert.Equal(1, holders);
    }

    [Fact]
    public async Task RemoveCard_ClearsIt_AndIsIdempotent()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var response = await Client.DeleteAsync($"{UsersUrl}/{user.Id}/card");
        var again = await Client.DeleteAsync($"{UsersUrl}/{user.Id}/card");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Null((await GetUserAsync(user.Id)).CardId);
    }

    [Fact]
    public async Task RemoveCard_FreesTheCardForAnotherUser()
    {
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        var jan = await CreateUserAsync("jan@example.com", "Jan");
        await AssignCardAsync(anna.Id, "04a2245b");

        await Client.DeleteAsync($"{UsersUrl}/{anna.Id}/card");
        await AssignCardAsync(jan.Id, "04a2245b");

        Assert.Null((await GetUserAsync(anna.Id)).CardId);
        Assert.Equal("04a2245b", (await GetUserAsync(jan.Id)).CardId);
    }

    [Fact]
    public async Task RemoveCard_UnknownUser_ReturnsNotFoundProblem()
    {
        var response = await Client.DeleteAsync($"{UsersUrl}/{Guid.NewGuid()}/card");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    // ---- pin ----

    private Task<HttpResponseMessage> PutPinAsync(Guid userId, string pinHash) =>
        Client.PutAsJsonAsync($"{UsersUrl}/{userId}/pin", new { pinHash }, Json);

    /// <summary>Holds the card to a reader (made here) and tells whether the terminal is told to ask for the PIN.</summary>
    private async Task<CardScanResult> ScanAsync(string cardId)
    {
        var response = await Client.PostAsJsonAsync($"{ApiRoot}/readers/reader-1/scans", new { cardId }, Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<CardScanResult>(response);
    }

    private async Task GiveRoomAReaderAsync() => await AssignReaderAsync((await CreateRoomAsync()).Id, "reader-1");

    [Fact]
    public async Task SetPin_ForAUserWithACard_ReturnsNoContent_AndTheTerminalAcceptsTheCardFromThenOn()
    {
        await GiveRoomAReaderAsync();
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");
        Assert.Equal(ScanDenialReason.PinNotSet, (await ScanAsync("04a2245b")).Reason);

        var response = await PutPinAsync(user.Id, TestPin.Hash("04a2245b", "1234"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True((await ScanAsync("04a2245b")).Granted);
    }

    [Fact]
    public async Task SetPin_AgainReplacesThePin_AndAnUpperCaseHashIsTheSameHash()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var first = await PutPinAsync(user.Id, TestPin.Hash("04a2245b", "1234"));
        var second = await PutPinAsync(user.Id, TestPin.Hash("04a2245b", "9876").ToUpperInvariant());

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
    }

    [Fact]
    public async Task SetPin_ForAUserWithoutACard_ReturnsConflict()
    {
        var user = await CreateUserAsync();

        var response = await PutPinAsync(user.Id, TestPin.Hash("04a2245b", "1234"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "card_required");
    }

    [Fact]
    public async Task SetPin_UnknownUser_ReturnsNotFoundProblem()
    {
        var response = await PutPinAsync(Guid.NewGuid(), TestPin.Hash("04a2245b", "1234"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234")] // the PIN itself instead of its hash
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public async Task SetPin_ThatIsNotASha256Hash_ReturnsValidationProblem(string pinHash)
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var response = await PutPinAsync(user.Id, pinHash);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("pinHash", problem.Errors.Keys);
    }

    [Fact]
    public async Task SetPin_WithoutAHash_ReturnsBadRequestProblem()
    {
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");

        var response = await Client.PutAsync($"{UsersUrl}/{user.Id}/pin", new StringContent("{}", Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task ThePin_BelongsToTheCard_ItGoesWhenTheCardIsRemovedOrReplaced_ButStaysWhenTheSameCardIsAssignedAgain()
    {
        await GiveRoomAReaderAsync();
        var user = await CreateUserAsync();
        await AssignCardAsync(user.Id, "04a2245b");
        await SetPinAsync(user.Id, "04a2245b");

        await AssignCardAsync(user.Id, "04A2245B"); // the same card again
        var sameCard = await ScanAsync("04a2245b");
        await Client.DeleteAsync($"{UsersUrl}/{user.Id}/card");
        await AssignCardAsync(user.Id, "04a2245b"); // the card comes back, the PIN does not
        var afterRemoval = await ScanAsync("04a2245b");
        await SetPinAsync(user.Id, "04a2245b");
        await AssignCardAsync(user.Id, "77ff0011"); // another card
        var otherCard = await ScanAsync("77ff0011");

        Assert.True(sameCard.Granted);
        Assert.Equal(ScanDenialReason.PinNotSet, afterRemoval.Reason);
        Assert.Equal(ScanDenialReason.PinNotSet, otherCard.Reason);
    }
}

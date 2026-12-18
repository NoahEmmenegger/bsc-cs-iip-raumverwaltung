using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public class NfcAuthEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string AuthUrl = "/api/auth_nfc";

    private static string CodesUrl(Guid userId) => $"{ApiRoot}/users/{userId}/nfc-codes";

    private static string WrongCodeFor(string code) => code == "000000" ? "000001" : "000000";

    private Task<HttpResponseMessage> PostCodeAsync(Guid userId, HttpClient? client = null) =>
        (client ?? Client).PostAsync(CodesUrl(userId), content: null);

    private async Task<OneTimeCodeDto> CreateCodeAsync(Guid userId, HttpClient? client = null)
    {
        var response = await PostCodeAsync(userId, client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<OneTimeCodeDto>(response);
    }

    private Task<HttpResponseMessage> AuthenticateAsync(Guid userId, string code, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync(AuthUrl, new { code, userId }, Json);

    private async Task<HttpClient> ClientWithAsync(IClock clock)
    {
        var client = Factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton(clock);
            }))
            .CreateClient();
        await AuthenticateAdminClientAsync(client, clock.UtcNow);
        return client;
    }

    // ---- create a code ----

    [Fact]
    public async Task CreateCode_ReturnsTheCodeWithItsTimes()
    {
        var user = await CreateUserAsync();
        var before = DateTimeOffset.UtcNow;

        var response = await PostCodeAsync(user.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await ReadAsync<OneTimeCodeDto>(response);
        Assert.True(OneTimeCode.IsWellFormed(created.Code), created.Code);
        Assert.InRange(created.CreatedAt, before.AddSeconds(-1), DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.Equal(OneTimeCode.ValidFor, created.ExpiresAt - created.CreatedAt);
        Assert.Equal(60, created.ExpiresInSeconds);
    }

    [Fact]
    public async Task CreateCode_WritesPropertiesInCamelCase_AndTheCodeAsAString()
    {
        var user = await CreateUserAsync();

        var json = await (await PostCodeAsync(user.Id)).Content.ReadAsStringAsync();

        Assert.Matches("\"code\":\"\\d{6}\"", json); // a string, so a leading zero is not lost
        Assert.Contains("\"createdAt\":\"", json);
        Assert.Contains("\"expiresAt\":\"", json);
        Assert.Contains("\"expiresInSeconds\":60", json);
    }

    [Fact]
    public async Task CreateCode_UnknownUser_ReturnsNotFoundProblem()
    {
        var response = await PostCodeAsync(Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "user_not_found");
    }

    [Fact]
    public async Task CreateCode_InactiveUser_ReturnsConflictProblem()
    {
        var user = await CreateUserAsync();
        await DeactivateAsync("users", user.Id);

        var response = await PostCodeAsync(user.Id);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "user_inactive");
    }

    [Fact]
    public async Task CreateCode_ManyParallelRequests_GetACodeOrAConflict_NeverAServerError()
    {
        var user = await CreateUserAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => PostCodeAsync(user.Id)));

        // Requests that collide on the user's single code lose with a 409 instead of failing.
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
            await AssertProblemAsync(response, HttpStatusCode.Conflict, "concurrent_update");
    }

    [Fact]
    public async Task CreateCode_UserIdThatIsNotAGuid_IsNotFound()
    {
        var response = await Client.PostAsync($"{ApiRoot}/users/not-a-guid/nfc-codes", content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- authenticate ----

    [Fact]
    public async Task Authenticate_RightCode_ReturnsTheUser()
    {
        var user = await CreateUserAsync("jan@example.com", "Jan Walker", "Admin");
        var code = await CreateCodeAsync(user.Id);

        var response = await AuthenticateAsync(user.Id, code.Code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"displayName\":\"Jan Walker\"", json);
        Assert.Contains("\"role\":\"Admin\"", json);
        var result = System.Text.Json.JsonSerializer.Deserialize<NfcAuthResult>(json, Json)!;
        Assert.Equal(new NfcAuthResult(user.Id, "Jan Walker", UserRole.Admin), result);
        Assert.DoesNotContain("jan@example.com", json); // nothing beyond what the reader needs
    }

    [Fact]
    public async Task Authenticate_TheSameCodeTwice_WorksOnlyOnce()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);

        var first = await AuthenticateAsync(user.Id, code.Code);
        var second = await AuthenticateAsync(user.Id, code.Code);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertProblemAsync(second, HttpStatusCode.Unauthorized, "invalid_code");
    }

    [Fact]
    public async Task Authenticate_WrongCode_ReturnsUnauthorizedProblem_AndTheRightCodeStillWorks()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);

        var wrong = await AuthenticateAsync(user.Id, WrongCodeFor(code.Code));
        var right = await AuthenticateAsync(user.Id, code.Code);

        await AssertProblemAsync(wrong, HttpStatusCode.Unauthorized, "invalid_code");
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
    }

    [Fact]
    public async Task Authenticate_AfterTooManyWrongGuesses_EvenTheRightCodeIsRefused()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);
        for (var i = 0; i < OneTimeCode.MaxFailedAttempts; i++)
            await AssertProblemAsync(await AuthenticateAsync(user.Id, WrongCodeFor(code.Code)), HttpStatusCode.Unauthorized);

        var response = await AuthenticateAsync(user.Id, code.Code);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_code");
        var fresh = await CreateCodeAsync(user.Id);
        Assert.Equal(HttpStatusCode.OK, (await AuthenticateAsync(user.Id, fresh.Code)).StatusCode);
    }

    [Fact]
    public async Task Authenticate_CodeOfAnotherUser_IsRefused()
    {
        var jan = await CreateUserAsync("jan@example.com");
        var anna = await CreateUserAsync("anna@example.com");
        var janCode = await CreateCodeAsync(jan.Id);
        var annaCode = await CreateCodeAsync(anna.Id);
        while (annaCode.Code == janCode.Code)
            annaCode = await CreateCodeAsync(anna.Id); // equal by chance: draw again so the codes differ

        var response = await AuthenticateAsync(anna.Id, janCode.Code);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_code");
        Assert.Equal(HttpStatusCode.OK, (await AuthenticateAsync(jan.Id, janCode.Code)).StatusCode);
    }

    [Fact]
    public async Task Authenticate_ANewCode_ReplacesThePreviousOne()
    {
        var user = await CreateUserAsync();
        var first = await CreateCodeAsync(user.Id);
        var second = await CreateCodeAsync(user.Id);
        while (second.Code == first.Code)
            second = await CreateCodeAsync(user.Id); // equal by chance: draw again so the codes differ

        var withOld = await AuthenticateAsync(user.Id, first.Code);
        var withNew = await AuthenticateAsync(user.Id, second.Code);

        await AssertProblemAsync(withOld, HttpStatusCode.Unauthorized, "invalid_code");
        Assert.Equal(HttpStatusCode.OK, withNew.StatusCode);
    }

    [Fact]
    public async Task Authenticate_UnknownUserAndWrongCode_AreAnsweredIdentically()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);

        var wrongCode = await AssertProblemAsync(
            await AuthenticateAsync(user.Id, WrongCodeFor(code.Code)), HttpStatusCode.Unauthorized, "invalid_code");
        var unknownUser = await AssertProblemAsync(
            await AuthenticateAsync(Guid.NewGuid(), code.Code), HttpStatusCode.Unauthorized, "invalid_code");

        Assert.Equal(wrongCode.Title, unknownUser.Title);
        Assert.Equal(wrongCode.Detail, unknownUser.Detail);
    }

    [Fact]
    public async Task Authenticate_UserDeactivatedAfterGettingACode_IsRefused()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);
        await DeactivateAsync("users", user.Id);

        var response = await AuthenticateAsync(user.Id, code.Code);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_code");
    }

    [Fact]
    public async Task Authenticate_ManyParallelRequestsWithTheRightCode_SucceedExactlyOnce()
    {
        var user = await CreateUserAsync();
        var code = await CreateCodeAsync(user.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => AuthenticateAsync(user.Id, code.Code)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(
            responses.Where(r => r.StatusCode != HttpStatusCode.OK),
            r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    // ---- time ----

    [Theory]
    [InlineData(59, HttpStatusCode.OK)]
    [InlineData(60, HttpStatusCode.Unauthorized)] // valid for 60 seconds: it is over at the 60th
    [InlineData(61, HttpStatusCode.Unauthorized)]
    [InlineData(3600, HttpStatusCode.Unauthorized)]
    public async Task Authenticate_DependsOnHowLongAgoTheCodeWasCreated(int secondsLater, HttpStatusCode expected)
    {
        var user = await CreateUserAsync();
        var clock = new TestClock(new DateTimeOffset(2030, 6, 3, 9, 0, 0, TimeSpan.Zero));
        using var client = await ClientWithAsync(clock);
        var code = await CreateCodeAsync(user.Id, client);
        Assert.Equal(clock.UtcNow.AddSeconds(60), code.ExpiresAt);

        clock.UtcNow = clock.UtcNow.AddSeconds(secondsLater);
        var response = await AuthenticateAsync(user.Id, code.Code, client);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Unauthorized)
            await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_code");
    }

    [Fact]
    public async Task Authenticate_AnExpiredCode_CanBeReplacedByANewOne()
    {
        var user = await CreateUserAsync();
        var clock = new TestClock(new DateTimeOffset(2030, 6, 3, 9, 0, 0, TimeSpan.Zero));
        using var client = await ClientWithAsync(clock);
        await CreateCodeAsync(user.Id, client);
        clock.UtcNow = clock.UtcNow.AddMinutes(5);

        var fresh = await CreateCodeAsync(user.Id, client);
        var response = await AuthenticateAsync(user.Id, fresh.Code, client);

        Assert.Equal(clock.UtcNow.AddSeconds(60), fresh.ExpiresAt);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- bad requests ----

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData(" 12345")]
    public async Task Authenticate_MalformedCode_ReturnsValidationProblem(string code)
    {
        var user = await CreateUserAsync();

        var response = await AuthenticateAsync(user.Id, code);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("code", problem.Errors.Keys);
        Assert.DoesNotContain("userId", problem.Errors.Keys);
    }

    [Fact]
    public async Task Authenticate_EmptyUserId_ReturnsValidationProblem()
    {
        var response = await AuthenticateAsync(Guid.Empty, "123456");

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("userId", problem.Errors.Keys);
    }

    [Theory]
    [InlineData("{}")] // nothing at all
    [InlineData("""{ "code": "123456" }""")] // no user id
    [InlineData("""{ "userId": "c7d4c0a2-6a37-4d6b-8b53-0d3d0e5b2a11" }""")] // no code
    [InlineData("""{ "code": "123456", "userId": "not-a-guid" }""")]
    [InlineData("""{ "code": 123456, "userId": "c7d4c0a2-6a37-4d6b-8b53-0d3d0e5b2a11" }""")] // a number, not a string
    [InlineData("not json")]
    public async Task Authenticate_UnreadableBody_ReturnsBadRequestProblem(string body)
    {
        var response = await Client.PostAsync(AuthUrl, new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task Authenticate_WithoutBody_ReturnsBadRequestProblem()
    {
        var response = await Client.PostAsync(AuthUrl, content: null);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Authenticate_OtherHttpMethods_AreNotAllowed()
    {
        var response = await Client.GetAsync(AuthUrl);

        await AssertProblemAsync(response, HttpStatusCode.MethodNotAllowed);
    }

    // ---- documentation ----

    [Fact]
    public async Task TheEndpoints_AreInTheOpenApiDocument_AtTheirPaths()
    {
        var json = await (await Client.GetAsync("/openapi/v1.json")).Content.ReadAsStringAsync();

        Assert.Contains("\"/api/auth_nfc\"", json);
        Assert.Contains("\"/api/v1/users/{userId}/nfc-codes\"", json);
    }

    private sealed class TestClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}

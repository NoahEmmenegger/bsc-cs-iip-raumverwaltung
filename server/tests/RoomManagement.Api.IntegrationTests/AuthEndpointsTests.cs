using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Register, log in, log out and ask who is logged in: the login of the web interface.</summary>
[Collection(ApiCollection.Name)]
public class AuthEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string AuthUrl = $"{ApiRoot}/auth";
    private const string Cookie = "rv_session";

    private static readonly DateTimeOffset Noon = new(2030, 6, 3, 12, 0, 0, TimeSpan.Zero);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        client.PostAsJsonAsync($"{AuthUrl}/{path}", body, Json);

    private static Task<HttpResponseMessage> LoginAsync(
        HttpClient client, string email = "jan@example.com", string password = DefaultPassword) =>
        PostAsync(client, "login", new { email, password });

    private static Task<HttpResponseMessage> MeAsync(HttpClient client) => client.GetAsync($"{AuthUrl}/me");

    /// <summary>The Set-Cookie header that sets the session cookie, or null.</summary>
    private static string? SessionCookieOf(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith($"{Cookie}=", StringComparison.Ordinal))
            : null;

    private static string TokenOf(HttpResponseMessage response) =>
        SessionCookieOf(response)![$"{Cookie}=".Length..].Split(';')[0];

    /// <summary>A request that carries the cookie by hand, like a script or a browser that was handed a token.</summary>
    private static HttpRequestMessage WithCookie(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", $"{Cookie}={token}");
        return request;
    }

    // ---- registering ----

    [Fact]
    public async Task Register_CreatesTheAccount_LogsTheUserIn_AndAnswersWithTheSession()
    {
        var browser = NewClient();

        var response = await PostAsync(browser, "register", new { email = "Jan@Example.COM", displayName = " Jan Doe ", password = DefaultPassword });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ReadAsync<SessionDto>(response);
        Assert.Equal("jan@example.com", session.User.Email);
        Assert.Equal("Jan Doe", session.User.DisplayName);
        Assert.Equal(UserRole.Member, session.User.Role);
        Assert.True(session.User.IsActive);
        Assert.Null(session.User.CardId);
        Assert.InRange(session.ExpiresAt, DateTimeOffset.UtcNow.AddDays(7).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(7).AddMinutes(1));
        Assert.EndsWith($"{ApiRoot}/users/{session.User.Id}", response.Headers.Location!.ToString());

        // The account is a user like any other, ...
        var fetched = await ReadAsync<UserDto>(await Client.GetAsync($"{ApiRoot}/users/{session.User.Id}"));
        Assert.Equal(session.User, fetched);
        // ... and the browser is logged in.
        var me = await ReadAsync<SessionDto>(await MeAsync(browser));
        Assert.Equal(session, me);
    }

    [Fact]
    public async Task Register_SetsASessionCookieThatScriptsCannotReadAndOtherSitesCannotUse()
    {
        var response = await PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });

        var cookie = SessionCookieOf(response);
        Assert.NotNull(cookie);
        Assert.Matches("^rv_session=[A-Za-z0-9_-]{43};", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase); // it outlives the browser window, for 7 days
        Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase); // this request used plain HTTP
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https", true)]
    [InlineData("HTTPS", true)]
    [InlineData("http", false)]
    public async Task TheCookie_IsSecure_WhenTheBrowserUsedHttps(string forwardedProto, bool secure)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{AuthUrl}/register")
        {
            Content = JsonContent.Create(new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword }, options: Json),
        };
        // The client's proxy hands on what the browser used; the API itself sees plain HTTP from the proxy.
        request.Headers.Add("X-Forwarded-Proto", forwardedProto);

        var response = await NewClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(secure, SessionCookieOf(response)!.Contains("; secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Register_NeverPutsTheTokenOrThePasswordInTheBody()
    {
        var response = await PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });

        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(TokenOf(response), body);
        Assert.DoesNotContain(DefaultPassword, body);
        Assert.DoesNotContain("pbkdf2", body);
        Assert.DoesNotContain("assword", body);
        Assert.Contains("\"expiresAt\":", body);
    }

    [Fact]
    public async Task TheAnswersAboutOnePerson_AreNotCached()
    {
        var register = await PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });
        var (browser, _) = await RegisterAsync("anna@example.com", "Anna");

        Assert.Equal("no-store", register.Headers.CacheControl?.ToString());
        Assert.Equal("no-store", (await LoginAsync(NewClient())).Headers.CacheControl?.ToString());
        Assert.Equal("no-store", (await MeAsync(browser)).Headers.CacheControl?.ToString());
        Assert.Equal("no-store", (await MeAsync(NewClient())).Headers.CacheControl?.ToString()); // also the refusal
    }

    [Theory]
    [InlineData("\"role\":\"Admin\"")]
    [InlineData("\"Role\":\"Admin\"")]
    [InlineData("\"isActive\":false")]
    public async Task Register_AlwaysCreatesAnActiveMember_WhateverTheBodyAsksFor(string extra)
    {
        var body = $$"""{"email":"jan@example.com","displayName":"Jan","password":"{{DefaultPassword}}",{{extra}}}""";

        var response = await NewClient().PostAsync($"{AuthUrl}/register", new StringContent(body, Encoding.UTF8, "application/json"));

        // Either the extra property is ignored or the request is refused; it is never obeyed.
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var session = await ReadAsync<SessionDto>(response);
            Assert.Equal(UserRole.Member, session.User.Role);
            Assert.True(session.User.IsActive);
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Register_TheSameEmailTwice_IsAConflict_IgnoringCase()
    {
        await RegisterAsync("jan@example.com");

        var response = await PostAsync(NewClient(), "register", new { email = "JAN@Example.com", displayName = "Someone else", password = "another password" });

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict, "user_email_taken");
        Assert.Contains("jan@example.com", problem.Detail);
        Assert.Null(SessionCookieOf(response));
    }

    [Fact]
    public async Task Register_AnEmailThatSomeoneElseCreated_IsAConflict_SoNobodyCanClaimTheirAccount()
    {
        await CreateUserAsync("admin@example.com", "Admin", role: "Admin"); // created with POST /users, no password

        var response = await PostAsync(NewClient(), "register", new { email = "admin@example.com", displayName = "Impostor", password = DefaultPassword });

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "user_email_taken");
        var login = await LoginAsync(NewClient(), "admin@example.com");
        await AssertProblemAsync(login, HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Theory]
    [InlineData("not-an-email", "Jan", "long enough password", "email")]
    [InlineData("", "Jan", "long enough password", "email")]
    [InlineData("jan@example.com", "", "long enough password", "displayName")]
    [InlineData("jan@example.com", "   ", "long enough password", "displayName")]
    [InlineData("jan@example.com", "Jan", "short", "password")]
    [InlineData("jan@example.com", "Jan", "", "password")]
    [InlineData("jan@example.com", "Jan", "        ", "password")]
    public async Task Register_WithInvalidFields_ReturnsAValidationProblem_AndCreatesNothing(
        string email, string displayName, string password, string field)
    {
        var response = await PostAsync(NewClient(), "register", new { email, displayName, password });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains(field, problem.Errors.Keys);
        Assert.Null(SessionCookieOf(response));
        Assert.Empty(await ReadAsync<List<UserDto>>(await Client.GetAsync($"{ApiRoot}/users?role=Member")));
    }

    [Fact]
    public async Task Register_ThePasswordHasALimit_SoNobodyMakesTheServerHashMegabytes()
    {
        var response = await PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = "Jan", password = new string('x', 129) });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("password", problem.Errors.Keys);
        Assert.DoesNotContain(new string('x', 129), string.Join(" ", problem.Errors.Values.SelectMany(v => v)));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(128)]
    public async Task Register_PasswordsOfTheAllowedLengths_AreAccepted(int length)
    {
        var password = new string('p', length);

        var (browser, session) = await RegisterAsync("jan@example.com", "Jan", password);

        Assert.Equal(HttpStatusCode.OK, (await MeAsync(browser)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewClient(), password: password)).StatusCode);
        Assert.NotEqual(Guid.Empty, session.User.Id);
    }

    [Fact]
    public async Task Register_ABodyThatLeavesSomethingOut_IsABadRequest()
    {
        var response = await PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = "Jan" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("null")]
    public async Task Register_ABodyThatIsNotAnObject_IsABadRequest(string body)
    {
        var response = await NewClient().PostAsync($"{AuthUrl}/register", new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task Register_ABodyThatIsNotJson_IsRefused()
    {
        var body = new StringContent("email=jan@example.com&password=x", Encoding.UTF8, "application/x-www-form-urlencoded");

        var response = await NewClient().PostAsync($"{AuthUrl}/register", body);

        // A form posted from another site cannot register or log in on behalf of a user: only JSON is accepted.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Register_ThenLoggingInInAnotherBrowser_Works()
    {
        await RegisterAsync("jan@example.com");
        var other = NewClient();

        var login = await LoginAsync(other);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(other)).StatusCode);
    }

    [Fact]
    public async Task Register_SeveralTimesWithTheSameEmailAtOnce_LetsExactlyOneIn()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(i =>
            PostAsync(NewClient(), "register", new { email = "jan@example.com", displayName = $"Jan {i}", password = $"password number {i}" })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var refused in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
            await AssertProblemAsync(refused, HttpStatusCode.Conflict, "user_email_taken");
        Assert.Single(await ReadAsync<List<UserDto>>(await Client.GetAsync($"{ApiRoot}/users?role=Member")));
    }

    // ---- logging in ----

    [Fact]
    public async Task Login_WithTheRightPassword_SetsTheCookie_AndAnswersWithTheSession()
    {
        var (_, registered) = await RegisterAsync();
        var browser = NewClient();

        var response = await LoginAsync(browser);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = await ReadAsync<SessionDto>(response);
        Assert.Equal(registered.User, session.User);
        Assert.NotNull(SessionCookieOf(response));
        Assert.DoesNotContain(TokenOf(response), await response.Content.ReadAsStringAsync());
        Assert.Equal(session, await ReadAsync<SessionDto>(await MeAsync(browser)));
    }

    [Fact]
    public async Task Login_EveryLoginGetsATokenOfItsOwn()
    {
        await RegisterAsync();

        var first = await LoginAsync(NewClient());
        var second = await LoginAsync(NewClient());

        Assert.NotEqual(TokenOf(first), TokenOf(second));
    }

    [Theory]
    [InlineData("JAN@EXAMPLE.COM")]
    [InlineData("  jan@example.com ")]
    public async Task Login_TheEmailIsNotCaseSensitive(string email)
    {
        await RegisterAsync("jan@example.com");

        var response = await LoginAsync(NewClient(), email);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_EveryWayToFail_IsAnsweredTheSame_AndSetsNoCookie()
    {
        await RegisterAsync("jan@example.com");
        var (_, inactive) = await RegisterAsync("inactive@example.com");
        await DeactivateAsync("users", inactive.User.Id);
        await CreateUserAsync("nopassword@example.com", "No Password");

        var attempts = new[]
        {
            await LoginAsync(NewClient(), "jan@example.com", "wrong password"),
            await LoginAsync(NewClient(), "nobody@example.com"),
            await LoginAsync(NewClient(), "not an email"),
            await LoginAsync(NewClient(), "inactive@example.com"),
            await LoginAsync(NewClient(), "nopassword@example.com"),
        };

        var problems = new List<Microsoft.AspNetCore.Mvc.ProblemDetails>();
        foreach (var attempt in attempts)
        {
            problems.Add(await AssertProblemAsync(attempt, HttpStatusCode.Unauthorized, "invalid_credentials"));
            Assert.Null(SessionCookieOf(attempt));
        }
        Assert.Single(problems.Select(p => p.Detail).Distinct()); // not even the text tells what was wrong
    }

    [Fact]
    public async Task Login_ThePasswordIsCaseSensitive_AndNotTrimmed()
    {
        await RegisterAsync();

        foreach (var password in new[] { DefaultPassword.ToUpperInvariant(), $" {DefaultPassword}", $"{DefaultPassword} " })
            await AssertProblemAsync(await LoginAsync(NewClient(), password: password), HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    [Fact]
    public async Task Login_ABodyThatLeavesSomethingOut_IsABadRequest()
    {
        var response = await PostAsync(NewClient(), "login", new { email = "jan@example.com" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Theory]
    [InlineData("", "x", "email")]
    [InlineData("jan@example.com", "", "password")]
    public async Task Login_WithAnEmptyField_ReturnsAValidationProblem(string email, string password, string field)
    {
        var response = await LoginAsync(NewClient(), email, password);

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains(field, problem.Errors.Keys);
    }

    [Fact]
    public async Task Login_AfterFiveWrongPasswords_TheAccountIsLocked_EvenForTheRightPassword()
    {
        await RegisterAsync();

        for (var i = 1; i < UserCredential.MaxFailedAttempts; i++)
            await AssertProblemAsync(await LoginAsync(NewClient(), password: "wrong password"), HttpStatusCode.Unauthorized, "invalid_credentials");
        var fifth = await LoginAsync(NewClient(), password: "wrong password");
        var right = await LoginAsync(NewClient());

        var problem = await AssertProblemAsync(fifth, HttpStatusCode.TooManyRequests, "login_locked");
        Assert.Contains("Try again after", problem.Detail);
        await AssertProblemAsync(right, HttpStatusCode.TooManyRequests, "login_locked");
        Assert.Null(SessionCookieOf(right));
    }

    [Fact]
    public async Task Login_ALockedAccountDoesNotLockAnother()
    {
        await RegisterAsync("jan@example.com");
        await RegisterAsync("anna@example.com", "Anna");
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await LoginAsync(NewClient(), "jan@example.com", "wrong password");

        var anna = await LoginAsync(NewClient(), "anna@example.com");

        Assert.Equal(HttpStatusCode.OK, anna.StatusCode);
    }

    [Fact]
    public async Task Login_ARightPasswordResetsTheCount()
    {
        await RegisterAsync();
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < UserCredential.MaxFailedAttempts - 1; i++)
                await LoginAsync(NewClient(), password: "wrong password");

            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewClient())).StatusCode);
        }
    }

    [Fact]
    public async Task Login_TheLockEndsAfterFifteenMinutes()
    {
        var clock = new ManualClock(Noon);
        var browser = TimedClient(clock);
        await PostAsync(browser, "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await LoginAsync(browser, password: "wrong password");

        clock.UtcNow = Noon.AddMinutes(14).AddSeconds(59);
        var stillLocked = await LoginAsync(browser);
        clock.UtcNow = Noon.AddMinutes(15);
        var unlocked = await LoginAsync(browser);

        await AssertProblemAsync(stillLocked, HttpStatusCode.TooManyRequests, "login_locked");
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
    }

    // ---- who is logged in ----

    [Fact]
    public async Task Me_WithoutACookie_IsUnauthorized()
    {
        var response = await MeAsync(NewClient());

        var problem = await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal("Unauthorized", problem.Title);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // the shape of a token, but nobody's
    public async Task Me_WithACookieThatMeansNothing_IsUnauthorized(string token)
    {
        using var request = WithCookie(HttpMethod.Get, $"{AuthUrl}/me", token);

        var response = await NewClient(handleCookies: false).SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task Me_ReflectsWhatChangedSinceTheLogin()
    {
        var (browser, session) = await RegisterAsync();
        var card = await browser.PutAsJsonAsync($"{ApiRoot}/users/{session.User.Id}/card", new { cardId = "04A2245B" }, Json);
        Assert.Equal(HttpStatusCode.NoContent, card.StatusCode);

        var me = await ReadAsync<SessionDto>(await MeAsync(browser));

        Assert.Equal("04a2245b", me.User.CardId);
        Assert.Equal(session.ExpiresAt, me.ExpiresAt); // the same session
    }

    [Fact]
    public async Task Me_AnAuthorizationHeader_IsNoSubstituteForTheCookie()
    {
        var (browser, _) = await RegisterAsync();
        var token = TokenOf(await LoginAsync(NewClient()));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{AuthUrl}/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await NewClient(handleCookies: false).SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(browser)).StatusCode);
    }

    [Fact]
    public async Task Me_TheTokenFromTheCookie_WorksInAnyClientThatSendsIt()
    {
        await RegisterAsync();
        var token = TokenOf(await LoginAsync(NewClient()));
        using var request = WithCookie(HttpMethod.Get, $"{AuthUrl}/me", token);

        var response = await NewClient(handleCookies: false).SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("jan@example.com", (await ReadAsync<SessionDto>(response)).User.Email);
    }

    // ---- logging out ----

    [Fact]
    public async Task Logout_EndsTheSession_AndRemovesTheCookie()
    {
        var (browser, _) = await RegisterAsync();

        var response = await browser.PostAsync($"{AuthUrl}/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = SessionCookieOf(response);
        Assert.NotNull(cookie);
        Assert.StartsWith($"{Cookie}=;", cookie); // no value
        Assert.Contains("expires=Thu, 01 Jan 1970", cookie, StringComparison.OrdinalIgnoreCase); // in the past: the browser drops it
        await AssertProblemAsync(await MeAsync(browser), HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task Logout_WithoutASession_IsNotAnError()
    {
        var response = await NewClient().PostAsync($"{AuthUrl}/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Logout_Twice_IsNotAnError()
    {
        var (browser, _) = await RegisterAsync();

        await browser.PostAsync($"{AuthUrl}/logout", content: null);
        var again = await browser.PostAsync($"{AuthUrl}/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task Logout_TheOldToken_IsDeadOnTheServer_EvenIfSomeoneKeptIt()
    {
        await RegisterAsync();
        var browser = NewClient();
        var token = TokenOf(await LoginAsync(browser));
        using var before = WithCookie(HttpMethod.Get, $"{AuthUrl}/me", token);
        var thief = NewClient(handleCookies: false);
        Assert.Equal(HttpStatusCode.OK, (await thief.SendAsync(before)).StatusCode);

        await browser.PostAsync($"{AuthUrl}/logout", content: null);

        using var after = WithCookie(HttpMethod.Get, $"{AuthUrl}/me", token);
        await AssertProblemAsync(await thief.SendAsync(after), HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task Logout_EndsOnlyThatBrowsersSession()
    {
        await RegisterAsync();
        var laptop = NewClient();
        var phone = NewClient();
        await LoginAsync(laptop);
        await LoginAsync(phone);

        await laptop.PostAsync($"{AuthUrl}/logout", content: null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(laptop)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(phone)).StatusCode);
    }

    [Fact]
    public async Task Logout_WithATokenThatMeansNothing_ChangesNothing()
    {
        var (browser, _) = await RegisterAsync();
        using var request = WithCookie(HttpMethod.Post, $"{AuthUrl}/logout", "garbage");

        var response = await NewClient(handleCookies: false).SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await MeAsync(browser)).StatusCode);
    }

    // ---- the end of a session ----

    [Fact]
    public async Task ASession_LastsSevenDays_NotLonger()
    {
        var clock = new ManualClock(Noon);
        var browser = TimedClient(clock);
        await PostAsync(browser, "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });

        clock.UtcNow = Noon.AddDays(7).AddTicks(-1);
        var justBefore = await MeAsync(browser);
        clock.UtcNow = Noon.AddDays(7);
        var atTheEnd = await MeAsync(browser);

        Assert.Equal(HttpStatusCode.OK, justBefore.StatusCode);
        Assert.Equal(Noon.AddDays(7), (await ReadAsync<SessionDto>(justBefore)).ExpiresAt);
        await AssertProblemAsync(atTheEnd, HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task ASession_IsNotExtendedByUsingIt()
    {
        var clock = new ManualClock(Noon);
        var browser = TimedClient(clock);
        await PostAsync(browser, "register", new { email = "jan@example.com", displayName = "Jan", password = DefaultPassword });

        clock.UtcNow = Noon.AddDays(6);
        await MeAsync(browser);
        clock.UtcNow = Noon.AddDays(7).AddMinutes(1);

        Assert.Equal(HttpStatusCode.Unauthorized, (await MeAsync(browser)).StatusCode);
    }

    [Fact]
    public async Task ADeactivatedUser_LosesTheirSessionAtOnce_AndCannotLogInAgain()
    {
        var (browser, session) = await RegisterAsync();
        await DeactivateAsync("users", session.User.Id);

        await AssertProblemAsync(await MeAsync(browser), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await LoginAsync(NewClient()), HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    // ---- the rest of the API ----

    [Fact]
    public async Task OpenEndpoints_DoNotMindACookieThatMeansNothing()
    {
        using var request = WithCookie(HttpMethod.Get, $"{ApiRoot}/rooms", "garbage");

        var response = await NewClient(handleCookies: false).SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task OpenEndpoints_DoNotNeedALogin_AndWorkWithOne()
    {
        var (browser, _) = await RegisterAsync();

        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"{ApiRoot}/rooms")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"{ApiRoot}/rooms")).StatusCode);
    }

    [Fact]
    public async Task TheDocumentation_ListsTheLoginEndpoints()
    {
        var document = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.GetProperty("/api/v1/auth/register").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/auth/login").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/auth/logout").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/api/v1/auth/me").TryGetProperty("get", out _));
    }

    /// <summary>A browser of its own, served by an app whose clock the test sets.</summary>
    private HttpClient TimedClient(ManualClock clock) => Factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(clock);
        }))
        .CreateClient();
}

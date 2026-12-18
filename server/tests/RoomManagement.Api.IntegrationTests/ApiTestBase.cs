using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>
/// Every test gets its own freshly migrated database and its own in-process app instance. <see cref="Client"/> is
/// logged in as an admin, who may do everything; <see cref="NewClient"/> makes a browser without a login.
/// </summary>
public abstract class ApiTestBase(PostgresFixture postgres) : IAsyncLifetime
{
    protected const string ApiRoot = "/api/v1";

    protected static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected PostgresFixture Postgres { get; } = postgres;
    protected string ConnectionString { get; private set; } = null!;
    protected ApiFactory Factory { get; private set; } = null!;
    protected HttpClient Client { get; private set; } = null!;

    protected const string FixtureAdminEmail = "fixture-admin@example.com";
    private Guid FixtureAdminId { get; set; }

    private readonly List<HttpClient> _clients = [];

    public async Task InitializeAsync()
    {
        ConnectionString = await Postgres.CreateDatabaseAsync();
        Factory = new ApiFactory(ConnectionString);
        Client = Factory.CreateClient();
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = User.Create(FixtureAdminEmail, "Fixture admin", UserRole.Admin, DateTimeOffset.UtcNow);
        FixtureAdminId = admin.Id;
        db.Users.Add(admin);
        await db.SaveChangesAsync();
        await AuthenticateAdminClientAsync(Client);
    }

    protected async Task AuthenticateAdminClientAsync(HttpClient client, DateTimeOffset? now = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = Session.Start(FixtureAdminId, now ?? DateTimeOffset.UtcNow, out var token);
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Add("Cookie", $"rv_session={token}");
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        _clients.ForEach(client => client.Dispose());
        await Factory.DisposeAsync();
    }

    /// <summary>Registers a user and has the admin give them the role.</summary>
    protected async Task<(HttpClient Browser, SessionDto Session)> RegisterWithRoleAsync(
        string role, string email = "facility@example.com", string displayName = "Frida")
    {
        var (browser, session) = await RegisterAsync(email, displayName);
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/users/{session.User.Id}", new { displayName, role }, Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (browser, session);
    }

    // ---- people who log in: every client keeps its own cookies, so each one is a browser of its own ----

    protected const string DefaultPassword = "correct horse";

    /// <summary>
    /// A client with cookies of its own, like another browser. It is not logged in. Without cookies it sends only the
    /// headers a test gives it (a script, or a browser that was handed a stolen token).
    /// </summary>
    protected HttpClient NewClient(bool handleCookies = true)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = handleCookies });
        _clients.Add(client);
        return client;
    }

    /// <summary>Registers a user in a browser of their own, which is logged in afterwards.</summary>
    protected async Task<(HttpClient Browser, SessionDto Session)> RegisterAsync(
        string email = "jan@example.com", string displayName = "Jan", string password = DefaultPassword)
    {
        var browser = NewClient();
        var response = await browser.PostAsJsonAsync($"{ApiRoot}/auth/register", new { email, displayName, password }, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (browser, await ReadAsync<SessionDto>(response));
    }

    // ---- arranging data through the API; each helper checks that the call it relies on succeeded ----

    protected async Task<UserDto> CreateUserAsync(string email = "jan@example.com", string displayName = "Jan", string role = "Member")
    {
        var response = await Client.PostAsJsonAsync($"{ApiRoot}/users", new { email, displayName, role }, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<UserDto>(response);
    }

    protected async Task<RoomDto> CreateRoomAsync(
        string name = "H2.301", string building = "Campus Rotkreuz", int floor = 3, int capacity = 24)
    {
        var response = await Client.PostAsJsonAsync($"{ApiRoot}/rooms", new { name, building, floor, capacity }, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<RoomDto>(response);
    }

    protected async Task AssignReaderAsync(Guid roomId, string readerId)
    {
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/rooms/{roomId}/reader", new { readerId }, Json);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    protected async Task AssignCardAsync(Guid userId, string cardId)
    {
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/users/{userId}/card", new { cardId }, Json);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>Defines the user's PIN the way a terminal or the web interface does: by its hash.</summary>
    protected async Task SetPinAsync(Guid userId, string cardId, string pin = "1234")
    {
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/users/{userId}/pin", new { pinHash = TestPin.Hash(cardId, pin) }, Json);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>A user who holds the card and has a PIN for it.</summary>
    protected async Task<UserDto> CreateUserWithCardAndPinAsync(
        string email, string displayName, string cardId, string pin = "1234")
    {
        var user = await CreateUserAsync(email, displayName);
        await AssignCardAsync(user.Id, cardId);
        await SetPinAsync(user.Id, cardId, pin);
        return user;
    }

    protected async Task<BookingDto> CreateBookingAsync(Guid roomId, Guid userId, DateTimeOffset start, DateTimeOffset end)
    {
        var response = await Client.PostAsJsonAsync($"{ApiRoot}/rooms/{roomId}/bookings", new { userId, start, end }, Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<BookingDto>(response);
    }

    protected async Task DeactivateAsync(string collection, Guid id)
    {
        var response = await Client.DeleteAsync($"{ApiRoot}/{collection}/{id}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    protected static string Iso(DateTimeOffset value) => Uri.EscapeDataString(value.ToString("O"));

    protected static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<T>(Json);
        return body ?? throw new InvalidOperationException("The response body was empty.");
    }

    /// <summary>Asserts an RFC 9457 problem response and returns it.</summary>
    protected static async Task<ProblemDetails> AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await ReadAsync<ProblemDetails>(response);
        Assert.Equal((int)status, problem.Status);
        if (code is not null)
            Assert.Equal(code, ((JsonElement)problem.Extensions["code"]!).GetString());

        return problem;
    }

    protected static async Task<HttpValidationProblemDetails> AssertValidationProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await ReadAsync<HttpValidationProblemDetails>(response);
        Assert.Equal("validation_failed", ((JsonElement)problem.Extensions["code"]!).GetString());
        return problem;
    }
}

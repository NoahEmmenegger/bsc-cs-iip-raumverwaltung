using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Health checks, API documentation and the startup migration.</summary>
[Collection(ApiCollection.Name)]
public class OperationsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    // ---- health ----

    [Fact]
    public async Task Live_ReturnsHealthy()
    {
        var response = await Client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_ReturnsHealthy_WhileTheDatabaseIsReachable()
    {
        var response = await Client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_ReturnsUnavailable_WhenTheDatabaseIsDown_ButLiveStaysHealthy()
    {
        using var factory = new ApiFactory("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2;Pooling=false");
        using var client = factory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    // ---- API documentation ----

    [Fact]
    public async Task InDevelopment_TheOpenApiDocumentAndSwaggerUiAreServed()
    {
        var document = await Client.GetAsync("/openapi/v1.json");
        var ui = await Client.GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.OK, document.StatusCode);
        var json = await document.Content.ReadAsStringAsync();
        Assert.Contains("Room Management API", json);
        Assert.Contains("/api/v1/users/{id}", json);
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        Assert.Equal("text/html", ui.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task TheOpenApiDocument_ListsEveryEndpointOfTheConcept()
    {
        (string Method, string Path)[] expected =
        [
            ("get", "/users"), ("post", "/users"), ("get", "/users/{id}"), ("put", "/users/{id}"), ("delete", "/users/{id}"),
            ("get", "/users/{userId}/bookings"),
            ("put", "/users/{id}/card"), ("delete", "/users/{id}/card"), ("put", "/users/{id}/pin"),
            ("get", "/rooms"), ("post", "/rooms"), ("get", "/rooms/{id}"), ("put", "/rooms/{id}"), ("delete", "/rooms/{id}"),
            ("get", "/rooms/by-reader/{readerId}"), ("put", "/rooms/{id}/reader"), ("delete", "/rooms/{id}/reader"),
            ("get", "/rooms/{roomId}/bookings"), ("post", "/rooms/{roomId}/bookings"), ("get", "/rooms/{roomId}/availability"),
            ("get", "/bookings/{id}"), ("post", "/bookings/{id}/cancel"), ("post", "/bookings/{id}/check-in"),
            ("get", "/rooms/{roomId}/free-slots"),
            ("post", "/readers/{readerId}/scans"), ("post", "/readers/{readerId}/authenticate"),
            ("post", "/readers/{readerId}/check-in"), ("post", "/readers/{readerId}/check-out"),
            ("get", "/bookings"), ("post", "/users/{id}/activate"), ("post", "/rooms/{id}/activate"),
            ("post", "/readers/{readerId}/api-key"), ("delete", "/readers/{readerId}/api-key"),
        ];

        using var document = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");

        var missing = expected
            .Where(e => !(paths.TryGetProperty($"{ApiRoot}{e.Path}", out var item) && item.TryGetProperty(e.Method, out _)))
            .Select(e => $"{e.Method.ToUpperInvariant()} {ApiRoot}{e.Path}")
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public async Task TheScanRequest_TakesOnlyARequiredCardId()
    {
        using var document = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));
        var schema = document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("CardScanRequest");

        var properties = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name);
        var required = schema.GetProperty("required").EnumerateArray().Select(p => p.GetString());
        Assert.Equal(["cardId"], properties);
        Assert.Equal(["cardId"], required);
    }

    [Theory]
    [InlineData("check-in")]
    [InlineData("check-out")]
    public async Task CheckInAndCheckOut_DocumentTheTicketHeader_AndTheOtherTerminalCallsDoNot(string call)
    {
        using var document = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));
        var paths = document.RootElement.GetProperty("paths");

        string[] HeadersOf(string path) => paths.GetProperty(path).GetProperty("post").TryGetProperty("parameters", out var parameters)
            ? parameters.EnumerateArray()
                .Where(p => p.GetProperty("in").GetString() == "header")
                .Select(p => p.GetProperty("name").GetString()!)
                .ToArray()
            : [];

        Assert.Equal(["X-Terminal-Ticket"], HeadersOf($"{ApiRoot}/readers/{{readerId}}/{call}"));
        Assert.Empty(HeadersOf($"{ApiRoot}/readers/{{readerId}}/authenticate"));
        Assert.Empty(HeadersOf($"{ApiRoot}/readers/{{readerId}}/scans"));
    }

    [Fact]
    public async Task TheOpenApiDocument_HasARelativeServerUrl_WhateverHostItIsRequestedWith()
    {
        // Behind the client's proxy the API sees its internal host name (see docker-compose), which a browser cannot reach.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/openapi/v1.json");
        request.Headers.Host = "server:8080";

        using var response = await Client.SendAsync(request);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var server = Assert.Single(document.RootElement.GetProperty("servers").EnumerateArray());
        Assert.Equal("/", server.GetProperty("url").GetString());
    }

    [Fact]
    public async Task InProduction_TheOpenApiDocumentAndSwaggerUiAreNotServed()
    {
        using var factory = new ApiFactory(ConnectionString, environment: "Production");
        using var client = factory.CreateClient();

        var document = await client.GetAsync("/openapi/v1.json");
        var ui = await client.GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.NotFound, document.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ui.StatusCode);
    }

    // ---- migration on startup ----
    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task InProduction_SwaggerCanBeConfiguredExplicitly(bool enabled, HttpStatusCode expected)
    {
        using var factory = new ApiFactory(ConnectionString, environment: "Production", swaggerEnabled: enabled);
        using var client = factory.CreateClient();

        Assert.Equal(expected, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(expected, (await client.GetAsync("/swagger/index.html")).StatusCode);
    }


    [Fact]
    public async Task MigrateOnStartup_CreatesTheSchemaInAnEmptyDatabase()
    {
        using var factory = new ApiFactory(await Postgres.CreateEmptyDatabaseAsync(), migrateOnStartup: true);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"{ApiRoot}/rooms");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    private const string AdminEmail = "root@admin.test";
    private const string AdminPassword = "the configured admin password";

    [Fact]
    public async Task AConfiguredAdmin_IsCreatedAfterTheMigrations_AndCanLogIn()
    {
        using var factory = new ApiFactory(
            await Postgres.CreateEmptyDatabaseAsync(), migrateOnStartup: true,
            adminEmail: AdminEmail, adminPassword: AdminPassword);
        using var client = factory.CreateClient();

        var login = await client.PostAsJsonAsync(
            $"{ApiRoot}/auth/login", new { email = AdminEmail, password = AdminPassword }, Json);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{ApiRoot}/users")).StatusCode);
    }

    [Theory]
    [InlineData("root@admin.test", null)]
    [InlineData(null, "a long enough password")]
    [InlineData("root@admin.test", "short")]
    [InlineData("not an address", "a long enough password")]
    public void AnIncompleteOrInvalidAdminConfiguration_StopsTheStart(string? email, string? password)
    {
        using var factory = new ApiFactory(ConnectionString, adminEmail: email, adminPassword: password);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("admin", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithoutTheFlag_NothingMigratesTheDatabase()
    {
        using var factory = new ApiFactory(await Postgres.CreateEmptyDatabaseAsync(), migrateOnStartup: false);
        using var client = factory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var rooms = await client.GetAsync($"{ApiRoot}/rooms");

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode); // reachable, just empty
        await AssertProblemAsync(rooms, HttpStatusCode.InternalServerError);
    }
}

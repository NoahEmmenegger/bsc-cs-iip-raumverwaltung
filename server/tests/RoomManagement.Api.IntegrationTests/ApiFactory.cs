using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomManagement.Application.Authentication;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Starts the real application in-process, pointed at the given database.</summary>
public sealed class ApiFactory(
    string connectionString,
    string environment = "Development",
    bool migrateOnStartup = false,
    bool? swaggerEnabled = null,
    string? adminEmail = null,
    string? adminPassword = null) : WebApplicationFactory<Program>
{
    /// <summary>The key that signs terminal tickets in the tests, so that a test can make tickets of its own.</summary>
    public const string TicketKey = "test-key-for-terminal-tickets-0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);

        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = connectionString,
                ["Database:MigrateOnStartup"] = migrateOnStartup.ToString(),
                ["Swagger:Enabled"] = swaggerEnabled?.ToString(),
                ["Terminal:TicketKey"] = TicketKey,
                // Always given, so that an Admin__Email in the environment of the test run has no effect.
                ["Admin:Email"] = adminEmail,
                ["Admin:Password"] = adminPassword,
            }));

        // The real password hasher, with so few rounds that tests which register and log in do not wait for it.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPasswordHasher>();
            services.AddSingleton<IPasswordHasher>(new Pbkdf2PasswordHasher(iterations: 10));
        });
    }
}

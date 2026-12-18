using System.Text.Json.Serialization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.OpenApi;
using RoomManagement.Api.Errors;

namespace RoomManagement.Api;

internal static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApi(this IServiceCollection services)
    {
        services.ConfigureHttpJsonOptions(options =>
        {
            // Enums travel as their names ("Admin"), never as numbers.
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
            // A body that leaves out a property is a bad request, not a request with default values.
            options.SerializerOptions.RespectRequiredConstructorParameters = true;
        });

        // Unreadable requests (broken JSON, missing body, ...) are thrown as exceptions in every environment, so
        // ApiExceptionHandler can answer them with problem details instead of an empty 400.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

        // Who is logged in, for the activity log; replaces the "nobody" that the infrastructure registers.
        services.AddHttpContextAccessor();
        services.AddScoped<RoomManagement.Application.Common.ICurrentActor, RoomManagement.Api.Authentication.HttpCurrentActor>();

        services.AddProblemDetails();
        services.AddExceptionHandler<ApiExceptionHandler>();

        // Behind the client's proxy the API sees plain HTTP. Which scheme the browser used arrives in X-Forwarded-Proto,
        // and the session cookie is Secure when that was HTTPS. The header can come from any sender because the API
        // is only reachable through the proxy; a sender who lies about it only changes the cookie they get themselves.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Room Management API";
            document.Info.Description = "Rooms, users, bookings and check-in and check-out at the rooms' NFC terminals.";
            // By default the server URL is built from the host of the request that fetched the document. Behind the
            // client's proxy that is the internal address (http://server:8080), which a browser cannot reach, so
            // "Try it out" in Swagger UI would fail. A relative URL resolves against the origin the document came from.
            document.Servers = [new OpenApiServer { Url = "/" }];
            return Task.CompletedTask;
        }));

        return services;
    }

    public static string GetRequiredConnectionString(this IConfiguration configuration) =>
        configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException(
            "No database configured: set the connection string 'ConnectionStrings:Default' " +
            "(environment variable ConnectionStrings__Default).");
}

using RoomManagement.Api;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Endpoints;
using RoomManagement.Application;
using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// The key that signs the tickets of PIN entries; without one every start uses a new random key.
builder.Services.AddApplication(
    serviceProvider => serviceProvider.GetRequiredService<IConfiguration>()["Terminal:TicketKey"],
    serviceProvider => serviceProvider.GetRequiredService<IConfiguration>()["Rooms:TimeZone"],
    serviceProvider => BillingConfiguration.Read(serviceProvider.GetRequiredService<IConfiguration>()));
builder.Services.AddInfrastructure(serviceProvider =>
    serviceProvider.GetRequiredService<IConfiguration>().GetRequiredConnectionString());
builder.Services.AddApi();

var app = builder.Build();

// Fail at startup rather than on the first request if the database is not configured.
_ = app.Configuration.GetRequiredConnectionString();

// Likewise for a ticket key that is too short and a time zone that is not known.
_ = app.Services.GetRequiredService<ITerminalTicketService>();
_ = app.Services.GetRequiredService<ILocalDay>();

// The issuer and account of the invoices; an invalid setting stops the start, the example data is reported.
if (app.Services.GetRequiredService<BillingSettings>().IsExample)
    app.Logger.LogWarning(
        "Billing:Iban is not set: invoices are issued with the example creditor and the example IBAN of the Swiss payment standards. Set the Billing settings before real invoices are sent.");

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    await app.Services.MigrateDatabaseAsync();

// After the migrations: the first admin comes from the configuration, everyone else gets their role from an admin.
await app.EnsureConfiguredAdminAsync();

// First, so that everything after it sees the scheme the browser used (see AddApi).
app.UseForwardedHeaders();

app.UseExceptionHandler();
app.UseStatusCodePages();

// Recognizes the user by the session cookie; the endpoints behind it decide what the caller may do.
app.UseMiddleware<SessionMiddleware>();

if (app.Configuration.GetValue<bool?>("Swagger:Enabled") ?? app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Room Management API v1"));
}

app.MapHealthEndpoints();

var api = app.MapGroup("/api/v1");
api.MapUserEndpoints();
api.MapRoomEndpoints();
api.MapBookingEndpoints();
api.MapBillingEndpoints();
api.MapActivityLogEndpoints();
api.MapReaderEndpoints();
api.MapNfcCodeEndpoints();
api.MapSessionEndpoints();

// Fixed path outside the versioned API (see AuthEndpoints.AuthNfcPath).
app.MapNfcAuthEndpoint();

app.Run();

// Lets the integration tests start the app through WebApplicationFactory<Program>.
public partial class Program;

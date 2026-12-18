using RoomManagement.Application.Authentication;

namespace RoomManagement.Api.Authentication;

internal static class ConfiguredAdmin
{
    /// <summary>
    /// Creates or updates the admin named by <c>Admin:Email</c> and <c>Admin:Password</c> (see
    /// <see cref="EnsureAdminHandler"/>). With neither set nothing happens; the database is not even asked.
    /// </summary>
    /// <exception cref="InvalidOperationException">Only one of the two is set, or one of them is not valid.</exception>
    public static async Task EnsureConfiguredAdminAsync(this WebApplication app)
    {
        var email = app.Configuration["Admin:Email"];
        var password = app.Configuration["Admin:Password"];

        // The compose files pass an unset variable on as an empty value, so empty means not configured.
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrEmpty(password))
            return;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Set both 'Admin:Email' and 'Admin:Password', or neither.");

        await using var scope = app.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<EnsureAdminHandler>();
        var result = await handler.HandleAsync(new AdminAccount(email, password), app.Lifetime.ApplicationStopping);

        if (!result.IsSuccess)
        {
            var details = result.Error!.ValidationErrors?.SelectMany(e => e.Value) ?? [result.Error.Message];
            throw new InvalidOperationException($"The configured admin is not valid: {string.Join(" ", details)}");
        }
    }
}

using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Auditing;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Billing;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Users;

namespace RoomManagement.Application;

public static class DependencyInjection
{
    /// <param name="terminalTicketKey">
    /// Returns the key that signs terminal tickets, or null for a random key of this process (see
    /// <see cref="HmacTerminalTicketService.FromKey"/>). Called when the service is first used, so it sees the final
    /// configuration.
    /// </param>
    /// <param name="timeZoneId">
    /// Returns the IANA time zone of the rooms (<c>Rooms:TimeZone</c>), which decides where a day ends; null for the
    /// default (see <see cref="ZonedLocalDay.DefaultTimeZoneId"/>). Called when first used, like the ticket key.
    /// </param>
    /// <param name="billingSettings">
    /// Returns who issues the invoices and how they are paid (see <see cref="BillingSettings"/>), or null for the
    /// example settings. Called when first used.
    /// </param>
    public static IServiceCollection AddApplication(
        this IServiceCollection services,
        Func<IServiceProvider, string?>? terminalTicketKey = null,
        Func<IServiceProvider, string?>? timeZoneId = null,
        Func<IServiceProvider, BillingSettings>? billingSettings = null)
    {
        services.AddSingleton(serviceProvider =>
        {
            var settings = billingSettings?.Invoke(serviceProvider) ?? new BillingSettings();
            settings.Validate();
            return settings;
        });

        services.AddValidatorsFromAssemblyContaining<CreateUserRequestValidator>(ServiceLifetime.Singleton);

        services.AddSingleton<ILocalDay>(serviceProvider => ZonedLocalDay.FromId(timeZoneId?.Invoke(serviceProvider)));

        services.AddSingleton<ITerminalTicketService>(serviceProvider =>
            HmacTerminalTicketService.FromKey(terminalTicketKey?.Invoke(serviceProvider)));

        services.AddScoped<CreateUserHandler>();
        services.AddScoped<GetUserHandler>();
        services.AddScoped<ListUsersHandler>();
        services.AddScoped<UpdateUserHandler>();
        services.AddScoped<DeactivateUserHandler>();
        services.AddScoped<ActivateUserHandler>();
        services.AddScoped<AssignCardHandler>();
        services.AddScoped<RemoveCardHandler>();

        services.AddScoped<CreateRoomHandler>();
        services.AddScoped<GetRoomHandler>();
        services.AddScoped<GetRoomByReaderHandler>();
        services.AddScoped<ListRoomsHandler>();
        services.AddScoped<UpdateRoomHandler>();
        services.AddScoped<DeactivateRoomHandler>();
        services.AddScoped<ActivateRoomHandler>();
        services.AddScoped<CreateReaderApiKeyHandler>();
        services.AddScoped<RemoveReaderApiKeyHandler>();
        services.AddScoped<AuthenticateReaderHandler>();
        services.AddScoped<AssignReaderHandler>();
        services.AddScoped<RemoveReaderHandler>();
        services.AddScoped<SetHourlyRateHandler>();

        services.AddScoped<CreateBookingHandler>();
        services.AddScoped<GetBookingHandler>();
        services.AddScoped<CancelBookingHandler>();
        services.AddScoped<DeleteBookingHandler>();
        services.AddScoped<CheckInBookingHandler>();
        services.AddScoped<ListBookingsHandler>();
        services.AddScoped<ListRoomBookingsHandler>();
        services.AddScoped<ListUserBookingsHandler>();
        services.AddScoped<GetRoomAvailabilityHandler>();
        services.AddScoped<GetRoomFreeSlotsHandler>();

        services.AddScoped<GetBookingCostHandler>();
        services.AddScoped<IssueInvoiceHandler>();
        services.AddScoped<IssueDueInvoicesHandler>();
        services.AddScoped<GetInvoiceHandler>();
        services.AddScoped<ListInvoicesHandler>();
        services.AddScoped<ChangePaymentStatusHandler>();
        services.AddScoped<GetInvoicePdfHandler>();

        services.AddScoped<ListActivityLogHandler>();

        services.AddScoped<ProcessCardScanHandler>();
        services.AddScoped<AuthenticatePinHandler>();
        services.AddScoped<CheckInAtReaderHandler>();
        services.AddScoped<CheckOutAtReaderHandler>();

        services.AddScoped<IssueOneTimeCodeHandler>();
        services.AddScoped<AuthenticateNfcHandler>();
        services.AddScoped<SetPinHandler>();

        // The web login: accounts with a password and the sessions they start.
        services.AddSingleton<IPasswordHasher>(_ => new Pbkdf2PasswordHasher());
        services.AddScoped<EnsureAdminHandler>();
        services.AddScoped<SessionAuthenticator>();
        services.AddScoped<RegisterUserHandler>();
        services.AddScoped<LoginHandler>();
        services.AddScoped<LogoutHandler>();
        services.AddScoped<GetCurrentSessionHandler>();

        return services;
    }
}

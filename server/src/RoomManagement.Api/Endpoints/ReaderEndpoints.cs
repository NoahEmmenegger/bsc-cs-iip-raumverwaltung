using Microsoft.AspNetCore.Mvc;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Api.Endpoints;

/// <summary>What a room's NFC terminal calls, in the order of the flow: scan, PIN, then check-in or check-out.</summary>
internal static class ReaderEndpoints
{
    /// <summary>The header that carries the ticket of a PIN entry to the booking, check-in and check-out calls.</summary>
    public const string TicketHeader = "X-Terminal-Ticket";

    public static RouteGroupBuilder MapReaderEndpoints(this RouteGroupBuilder api)
    {
        var readers = api.MapGroup("/readers").WithTags("Readers");

        readers.MapPost("/{readerId}/scans", async (
                    string readerId, CardScanRequest request, ProcessCardScanHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(readerId, request, ct)).ToHttpResult(scan => Results.Ok(scan)))
            .WithName("ProcessCardScan")
            .WithSummary("Called by a room's NFC terminal when a card is held to it; says whether to ask for the PIN.")
            .WithDescription(
                "Identifies the card only: nothing is checked in or changed. 'granted' tells the terminal to go on and " +
                "ask for the PIN (POST .../authenticate); otherwise 'reason' says why not: UserUnknown (the terminal " +
                "shows the QR code for registering the card), PinNotSet (the user has to define a PIN in the web " +
                "interface first), UserInactive or RoomInactive. No personal data is returned. " +
                "A malformed card id is a 400, an unknown reader a 404.")
            .Produces<CardScanResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        readers.MapPost("/{readerId}/authenticate", async (
                    string readerId, PinAuthRequest request, AuthenticatePinHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(readerId, request, ct)).ToHttpResult(result => Results.Ok(result)))
            .WithName("AuthenticatePin")
            .WithSummary("Checks the PIN that the user entered at a room's terminal after holding their card to it.")
            .WithDescription(
                "Body: the card id and the SHA-256 hash of \"{cardId}:{pin}\" as 64 hexadecimal characters (the card id " +
                "as stored, lowercase); the API never sees the PIN. A right PIN answers 'granted' with the user, the " +
                "user's booking that is checked in here ('checkedInBookingId', null if none, so a terminal can offer " +
                $"check-out) and a ticket. Send the ticket in the {TicketHeader} header with the booking, check-in or " +
                $"check-out; it is valid for {HmacTerminalTicketService.ValidFor.TotalMinutes:0} minutes. " +
                $"After {UserPin.MaxFailedAttempts} wrong PINs the PIN is locked for " +
                $"{UserPin.LockDuration.TotalMinutes:0} minutes ('Locked' with 'lockedUntil'). Other reasons: " +
                "InvalidPin (also for a card that no user has), PinNotSet, UserInactive. A malformed card id or hash " +
                "is a 400 and does not count as an attempt; an unknown reader is a 404.")
            .Produces<PinAuthResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        readers.MapPost("/{readerId}/check-in", async (
                    string readerId,
                    CheckInRequest request,
                    [FromHeader(Name = TicketHeader)] string? ticket,
                    CheckInAtReaderHandler handler,
                    CancellationToken ct) =>
                (await handler.HandleAsync(readerId, request, ticket, ct)).ToHttpResult(result => Results.Ok(result)))
            .WithName("CheckInAtReader")
            .WithSummary("Checks the user in to their booking in the reader's room, after the PIN.")
            .WithDescription(
                $"Needs the ticket of the PIN entry in the {TicketHeader} header (401 'invalid_ticket' if it is " +
                "missing, expired or for another user or reader). Checks in the user's earliest booking in this room " +
                $"whose check-in window is open ({Booking.CheckInLeadTime.TotalMinutes:0} minutes before it starts " +
                "until it ends), or only the booking named by 'bookingId'. The answer is always 200 for a known " +
                "reader: 'granted' tells the terminal to show green or red, and 'reason' says why a check-in was " +
                "denied. Without a booking it is denied; nothing is ever created. An unknown reader is a 404.")
            .Produces<CheckInResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        readers.MapPost("/{readerId}/check-out", async (
                    string readerId,
                    CheckOutRequest request,
                    [FromHeader(Name = TicketHeader)] string? ticket,
                    CheckOutAtReaderHandler handler,
                    CancellationToken ct) =>
                (await handler.HandleAsync(readerId, request, ticket, ct)).ToHttpResult(result => Results.Ok(result)))
            .WithName("CheckOutAtReader")
            .WithSummary("Checks the user out of their booking in the reader's room, after the PIN.")
            .WithDescription(
                $"Needs the ticket of the PIN entry in the {TicketHeader} header (401 'invalid_ticket' if it is " +
                "missing, expired or for another user or reader). Ends the user's checked-in booking in this room " +
                "that is not over yet: a booking that is still running ends now, so the rest of its time is free " +
                "again; one that has not begun is cancelled. Answers 200 with 'granted' and, if denied, 'reason' " +
                "(UserUnknown, NotCheckedIn). An unknown reader is a 404.")
            .Produces<CheckOutResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        readers.MapPost("/{readerId}/api-key", async (
                    string readerId, CreateReaderApiKeyHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(readerId, ct)).ToHttpResult(apiKey => Results.Ok(apiKey)))
            .WithName("CreateReaderApiKey")
            .RequireAdmin()
            .WithSummary("Creates the API key of a scanner, with which it books its own room.")
            .WithDescription(
                "For admins. {readerId} is the scanner's id (e.g. its UUID). A new key replaces the previous one, which " +
                "stops working. This response is the only time the key is visible: the server keeps just a hash. The " +
                "scanner sends it as 'Authorization: Bearer <key>' together with the PIN ticket when booking. The reader does " +
                "not have to be assigned to a room yet.")
            .Produces<ReaderApiKeyDto>()
            .ProducesValidationProblem();

        readers.MapDelete("/{readerId}/api-key", async (
                    string readerId, RemoveReaderApiKeyHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(readerId, ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("RemoveReaderApiKey")
            .RequireAdmin()
            .WithSummary("Removes the API key of a scanner, e.g. when the device is lost. It can no longer book.")
            .WithDescription("For admins. 404 'api_key_not_found' if the scanner has no key.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}

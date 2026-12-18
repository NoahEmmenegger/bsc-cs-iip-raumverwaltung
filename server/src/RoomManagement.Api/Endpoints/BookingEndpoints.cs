using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.Endpoints;

internal static class BookingEndpoints
{
    public static RouteGroupBuilder MapBookingEndpoints(this RouteGroupBuilder api)
    {
        var ofRoom = api.MapGroup("/rooms/{roomId:guid}").WithTags("Bookings");

        ofRoom.MapGet("/bookings", async (
                    Guid roomId,
                    DateTimeOffset? from,
                    DateTimeOffset? to,
                    Guid? userId,
                    bool? activeOnly,
                    ListRoomBookingsHandler handler,
                    CancellationToken ct) =>
                (await handler.HandleAsync(roomId, new ListBookingsQuery(from, to, userId, activeOnly ?? false), ct))
                .ToHttpResult(list => Results.Ok(list)))
            .WithName("ListRoomBookings")
            .WithSummary("Lists the room's bookings, ordered by start; optionally only those overlapping from–to, only one user's, and/or only those not cancelled or checked out.")
            .Produces<IReadOnlyList<BookingDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        ofRoom.MapPost("/bookings", async (
                    Guid roomId,
                    CreateBookingRequest request,
                    [FromHeader(Name = ReaderEndpoints.TicketHeader)] string? ticket,
                    HttpContext http,
                    CreateBookingHandler handler,
                    AuthenticateReaderHandler scanners,
                    CancellationToken ct) =>
                {
                    // A request with an API key is judged as the scanner's, whatever cookie comes with it.
                    if (BearerToken.From(http.Request) is not { } apiKey)
                        return Created(await handler.HandleAsync(roomId, request, http.User.GetActor(), ct));

                    var scanner = await scanners.HandleAsync(apiKey, ct);
                    return scanner.IsSuccess
                        ? Created(await handler.HandleForScannerAsync(roomId, request, scanner.Value, ticket, ct))
                        : scanner.Error!.ToProblem();
                })
            .WithName("CreateBooking")
            .WithSummary("Books the room for a user. Rooms cannot be double-booked; back-to-back bookings are fine.")
            .WithDescription(
                "Needs a login or the API key and terminal ticket of the room's scanner. Users book for themselves; facility managers and " +
                "admins may book for anyone (401 'login_required' without a login, 403 'forbidden' for someone else). " +
                "A scanner sends its key as 'Authorization: Bearer <key>' and may book only the room that its reader " +
                "is assigned to, for the user verified by the PIN ticket in the X-Terminal-Ticket header (401 'invalid_api_key' or 'invalid_ticket', 403 'forbidden' for another room).")
            .Produces<BookingDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        ofRoom.MapGet("/availability", async (
                    Guid roomId, DateTimeOffset from, DateTimeOffset to, GetRoomAvailabilityHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(roomId, new AvailabilityQuery(from, to), ct)).ToHttpResult(a => Results.Ok(a)))
            .WithName("GetRoomAvailability")
            .WithSummary("Tells whether the room is free between from and to. An inactive room is never available.")
            .Produces<RoomAvailabilityDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        ofRoom.MapGet("/free-slots", async (Guid roomId, GetRoomFreeSlotsHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(roomId, ct)).ToHttpResult(slots => Results.Ok(slots)))
            .WithName("GetRoomFreeSlots")
            .WithSummary("Lists the room's free 30-minute slots from now until the end of the day.")
            .WithDescription(
                "Slots start on the hour and the half hour; the one that contains the current time is the first. A slot " +
                "is free if no booking (other than a cancelled one) overlaps any part of it. The day ends at midnight in " +
                "the time zone of the rooms (Rooms:TimeZone, Europe/Zurich by default); times are returned in UTC. " +
                "Book a free slot with POST .../bookings. An inactive room has no free slots.")
            .Produces<RoomFreeSlotsDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        var bookings = api.MapGroup("/bookings").WithTags("Bookings");

        bookings.MapGet("/{id:guid}", async (Guid id, GetBookingHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, ct)).ToHttpResult(booking => Results.Ok(booking)))
            .WithName("GetBooking")
            .WithSummary("Gets one booking.")
            .Produces<BookingDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        bookings.MapPost("/{id:guid}/cancel", async (
                    Guid id, ClaimsPrincipal user, CancelBookingHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("CancelBooking")
            .WithSummary("Cancels a booking that has not been checked in. The slot becomes free again.")
            .WithDescription(
                "The booking stays in the lists as Cancelled; to remove it for good use DELETE. For the user whose " +
                "booking it is, facility managers and admins (401 'login_required' without a login, 403 'forbidden' " +
                "as someone else).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        bookings.MapDelete("/{id:guid}", async (
                    Guid id, ClaimsPrincipal user, DeleteBookingHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("DeleteBooking")
            .WithSummary("Deletes a booking for good.")
            .WithDescription(
                "Works for a booking of any status, also one that was checked in or out. Unlike cancel, nothing is kept: " +
                "the booking is gone from every list, so is the record of its check-in and check-out, and the time is " +
                "free again. For the user whose booking it is and admins; facility managers cancel instead " +
                "(401 'login_required' without a login, 403 'forbidden' as someone else).")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        bookings.MapPost("/{id:guid}/check-in", async (Guid id, CheckInBookingHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("CheckInBooking")
            .RequireRole(UserRole.FacilityManager)
            .WithDescription("For facility managers and admins.")
            .WithSummary("Checks a booking in by hand, from 10 minutes before it starts until it ends. Users normally check in at the room's terminal.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        bookings.MapGet("/", async (
                    Guid? roomId, Guid? userId, DateTimeOffset? from, DateTimeOffset? to, bool? activeOnly,
                    ListBookingsHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(roomId, new ListBookingsQuery(from, to, userId, activeOnly ?? false), ct))
                .ToHttpResult(list => Results.Ok(list)))
            .WithName("ListBookings")
            .RequireRole(UserRole.FacilityManager)
            .WithDescription("For facility managers and admins.")
            .WithSummary("Lists the bookings of all rooms, ordered by start; optionally only one room's, one user's, those overlapping from–to, and/or only those not cancelled or checked out.")
            .Produces<IReadOnlyList<BookingDto>>()
            .ProducesValidationProblem();

        var ofUser = api.MapGroup("/users/{userId:guid}").WithTags("Bookings");

        ofUser.MapGet("/bookings", async (
                    Guid userId, DateTimeOffset? from, DateTimeOffset? to, bool? activeOnly,
                    ListUserBookingsHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(userId, new ListBookingsQuery(from, to, ActiveOnly: activeOnly ?? false), ct))
                .ToHttpResult(list => Results.Ok(list)))
            .WithName("ListUserBookings")
            .RequireSelfOrRole("userId", UserRole.FacilityManager)
            .WithDescription("For the user themselves, facility managers and admins.")
            .WithSummary("Lists the user's bookings in any room, ordered by start; optionally only those overlapping from–to and/or only those not cancelled or checked out.")
            .Produces<IReadOnlyList<BookingDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static IResult Created(Result<BookingDto> result) =>
        result.ToHttpResult(booking => Results.CreatedAtRoute("GetBooking", new { id = booking.Id }, booking));
}

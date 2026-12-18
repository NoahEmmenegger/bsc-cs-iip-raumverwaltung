using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Common;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Bookings;

internal static class BookingErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("booking_not_found", $"Booking '{id}' was not found.");

    public static Error Overlap() =>
        Error.Conflict("booking_overlap", "The room is already booked during this time.");

    public static Error RoomInactive(Guid roomId) =>
        Error.Conflict("room_inactive", $"Room '{roomId}' is inactive and cannot be booked.");

    public static Error UserInactive(Guid userId) =>
        Error.Conflict("user_inactive", $"User '{userId}' is inactive and cannot book rooms.");

    public static Error UserDoesNotExist(Guid userId) => Error.Validation(new Dictionary<string, string[]>
    {
        [nameof(CreateBookingRequest.UserId)] = [$"User '{userId}' does not exist."],
    });

    public static Error InvalidState(string message) => Error.Conflict("booking_invalid_state", message);
}

internal static class BookingRepositoryExtensions
{
    /// <summary>True if no non-cancelled booking of the room overlaps [<paramref name="start"/>, <paramref name="end"/>).</summary>
    public static async Task<bool> IsSlotFreeAsync(
        this IBookingRepository bookings, Guid roomId, DateTimeOffset start, DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        var inRange = await bookings.ListByRoomAsync(roomId, start, end, null, false, cancellationToken);
        return !inRange.Any(b => b.Overlaps(start, end));
    }
}

/// <summary>
/// Books a room. Users book for themselves; a facility manager or an admin may book for anyone. A room's scanner may
/// book its own room for the user who authenticated at the terminal.
/// </summary>
public sealed class CreateBookingHandler(
    IRoomRepository rooms,
    IUserRepository users,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IValidator<CreateBookingRequest> validator,
    IClock clock,
    ITerminalTicketService tickets)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<BookingDto>> HandleAsync(
        Guid roomId, CreateBookingRequest request, Actor? actor, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;
        if (UserAccessPolicy.CheckOwner(actor, request.UserId, UserRole.FacilityManager) is { } denied)
            return denied;

        var room = await rooms.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(roomId);

        return await BookAsync(room, request, cancellationToken);
    }

    /// <summary>The same for a scanner, which may book only the room that its reader is assigned to.</summary>
    /// <param name="scanner">The reader whose API key came with the request (see <see cref="AuthenticateReaderHandler"/>).</param>
    public async Task<Result<BookingDto>> HandleForScannerAsync(
        Guid roomId, CreateBookingRequest request, ReaderId scanner, string? ticket, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var room = await rooms.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(roomId);
        if (room.ReaderId != scanner)
            return ReaderApiKeyErrors.NotOwnRoom();
        if (!tickets.IsValid(ticket, request.UserId, scanner, clock.UtcNow))
            return TerminalErrors.InvalidTicket();

        return await BookAsync(room, request, cancellationToken, request.UserId);
    }

    private async Task<Result<BookingDto>> BookAsync(
        Room room, CreateBookingRequest request, CancellationToken cancellationToken, Guid? verifiedActorUserId = null)
    {
        var user = await users.GetByIdAsync(request.UserId, cancellationToken);
        if (user is null)
            return BookingErrors.UserDoesNotExist(request.UserId);

        if (!room.IsActive)
            return BookingErrors.RoomInactive(room.Id);
        if (!user.IsActive)
            return BookingErrors.UserInactive(user.Id);

        if (!await bookings.IsSlotFreeAsync(room.Id, request.Start, request.End, cancellationToken))
            return BookingErrors.Overlap();

        var booking = Booking.Create(room.Id, user.Id, request.Start, request.End);
        bookings.Add(booking);
        await unitOfWork.SaveChangesAsync(cancellationToken, verifiedActorUserId);

        return BookingDto.From(booking);
    }
}

public sealed class GetBookingHandler(IBookingRepository bookings)
{
    public async Task<Result<BookingDto>> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(id, cancellationToken);
        return booking is null ? BookingErrors.NotFound(id) : BookingDto.From(booking);
    }
}

/// <summary>
/// Cancels a booking that has not been checked in; it stays in the lists as <c>Cancelled</c>. Allowed for the user
/// whose booking it is, a facility manager and an admin (see <see cref="UserAccessPolicy"/>).
/// </summary>
public sealed class CancelBookingHandler(IBookingRepository bookings, IUnitOfWork unitOfWork)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result> HandleAsync(Guid id, Actor? actor, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(id, cancellationToken);
        if (booking is null)
            return BookingErrors.NotFound(id);
        if (UserAccessPolicy.CheckOwner(actor, booking.UserId, UserRole.FacilityManager) is { } denied)
            return denied;

        try
        {
            booking.Cancel();
        }
        catch (InvalidStateTransitionException ex)
        {
            return BookingErrors.InvalidState(ex.Message);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// Deletes a booking for good, whatever its status: unlike a cancelled booking it is gone from every list, and so is
/// the record of a check-in or check-out. Because that record is lost, only the user whose booking it is and an admin
/// may do this (see <see cref="UserAccessPolicy"/>); a facility manager cancels instead.
/// </summary>
public sealed class DeleteBookingHandler(IBookingRepository bookings, IUnitOfWork unitOfWork)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result> HandleAsync(Guid id, Actor? actor, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(id, cancellationToken);
        if (booking is null)
            return BookingErrors.NotFound(id);
        if (UserAccessPolicy.CheckOwner(actor, booking.UserId) is { } denied)
            return denied;

        bookings.Remove(booking);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}

/// <summary>Manual check-in by booking id, by a facility manager or an admin; card scans go through <c>ProcessCardScanHandler</c>.</summary>
public sealed class CheckInBookingHandler(IBookingRepository bookings, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(id, cancellationToken);
        if (booking is null)
            return BookingErrors.NotFound(id);

        try
        {
            booking.CheckIn(clock.UtcNow);
        }
        catch (InvalidStateTransitionException ex)
        {
            return BookingErrors.InvalidState(ex.Message);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>The bookings of all rooms and users: the overview of a facility manager.</summary>
public sealed class ListBookingsHandler(IBookingRepository bookings, IValidator<ListBookingsQuery> validator)
{
    /// <param name="roomId">Only this room's bookings; null for all rooms.</param>
    public async Task<Result<IReadOnlyList<BookingDto>>> HandleAsync(
        Guid? roomId, ListBookingsQuery query, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        var result = await bookings.ListAsync(
            roomId, query.UserId, query.From, query.To, query.ActiveOnly, cancellationToken);
        return Result<IReadOnlyList<BookingDto>>.Success(BookingDto.FromAll(result));
    }
}

public sealed class ListRoomBookingsHandler(
    IRoomRepository rooms, IBookingRepository bookings, IValidator<ListBookingsQuery> validator)
{
    public async Task<Result<IReadOnlyList<BookingDto>>> HandleAsync(
        Guid roomId, ListBookingsQuery query, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        if (await rooms.GetByIdAsync(roomId, cancellationToken) is null)
            return RoomErrors.NotFound(roomId);

        var result = await bookings.ListByRoomAsync(
            roomId, query.From, query.To, query.UserId, query.ActiveOnly, cancellationToken);
        // No implicit conversion here: C# does not allow user-defined conversions from interface types.
        return Result<IReadOnlyList<BookingDto>>.Success(BookingDto.FromAll(result));
    }
}

public sealed class ListUserBookingsHandler(
    IUserRepository users, IBookingRepository bookings, IValidator<ListBookingsQuery> validator)
{
    public async Task<Result<IReadOnlyList<BookingDto>>> HandleAsync(
        Guid userId, ListBookingsQuery query, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        if (await users.GetByIdAsync(userId, cancellationToken) is null)
            return UserErrors.NotFound(userId);

        var result = await bookings.ListByUserAsync(userId, query.From, query.To, query.ActiveOnly, cancellationToken);
        return Result<IReadOnlyList<BookingDto>>.Success(BookingDto.FromAll(result));
    }
}

public sealed class GetRoomAvailabilityHandler(
    IRoomRepository rooms, IBookingRepository bookings, IValidator<AvailabilityQuery> validator)
{
    /// <summary>An inactive room is never available.</summary>
    public async Task<Result<RoomAvailabilityDto>> HandleAsync(
        Guid roomId, AvailabilityQuery query, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        var room = await rooms.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(roomId);

        var isAvailable = room.IsActive
            && await bookings.IsSlotFreeAsync(room.Id, query.From, query.To, cancellationToken);

        return new RoomAvailabilityDto(room.Id, query.From, query.To, isAvailable);
    }
}

/// <summary>
/// The free time of a room from now until the end of the day, in slots of 30 minutes on the hour and the half hour. The
/// slot that contains the current time is the first one. A slot is free if no booking that counts overlaps any part of it.
/// </summary>
public sealed class GetRoomFreeSlotsHandler(
    IRoomRepository rooms, IBookingRepository bookings, IClock clock, ILocalDay localDay)
{
    public static readonly TimeSpan SlotLength = TimeSpan.FromMinutes(30);

    /// <summary>An inactive room has no free slots, like it is never available.</summary>
    public async Task<Result<RoomFreeSlotsDto>> HandleAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var room = await rooms.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(roomId);

        var now = clock.UtcNow.ToUniversalTime();
        var endOfDay = localDay.EndOfDay(now).ToUniversalTime();
        var slots = new List<FreeSlotDto>();

        if (room.IsActive)
        {
            var firstStart = new DateTimeOffset(now.UtcTicks - now.UtcTicks % SlotLength.Ticks, TimeSpan.Zero);
            var booked = await bookings.ListByRoomAsync(room.Id, firstStart, endOfDay, null, false, cancellationToken);

            for (var start = firstStart; start + SlotLength <= endOfDay; start += SlotLength)
            {
                var end = start + SlotLength;
                if (!booked.Any(b => b.Overlaps(start, end))) // a cancelled booking never overlaps
                    slots.Add(new FreeSlotDto(start, end));
            }
        }

        return new RoomFreeSlotsDto(room.Id, now, endOfDay, slots);
    }
}

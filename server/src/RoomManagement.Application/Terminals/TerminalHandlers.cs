using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Terminals;

internal static class TerminalErrors
{
    public static Error InvalidTicket() =>
        Error.Unauthorized("invalid_ticket", "The terminal ticket is missing, invalid or expired. Enter the PIN again.");
}

/// <summary>
/// The user entered a PIN at a room's terminal after holding their card to it. A right PIN is answered with a ticket
/// for the steps that follow; a wrong one is counted, and the PIN is locked after too many of them.
/// </summary>
public sealed class AuthenticatePinHandler(
    IRoomRepository rooms,
    IUserRepository users,
    IUserPinRepository pins,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IClock clock,
    ITerminalTicketService tickets,
    IValidator<PinAuthRequest> validator)
{
    /// <returns>
    /// A validation error for a malformed card id or PIN hash (not counted as an attempt), a failed result (not found)
    /// if no room has this reader, otherwise a granted or denied <see cref="PinAuthResult"/>.
    /// </returns>
    public async Task<Result<PinAuthResult>> HandleAsync(
        string? readerId, PinAuthRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        if (!ReaderId.TryCreate(readerId, out var id, out _))
            return RoomErrors.ReaderNotFound(readerId);

        var room = await rooms.GetByReaderIdAsync(id, cancellationToken);
        if (room is null)
            return RoomErrors.ReaderNotFound(readerId);

        // An unknown card and a wrong PIN are answered alike.
        var user = await users.GetByCardIdAsync(CardId.Create(request.CardId), cancellationToken);
        if (user is null)
            return PinAuthResult.Deny(PinDenialReason.InvalidPin);
        if (!user.IsActive)
            return PinAuthResult.Deny(PinDenialReason.UserInactive);

        var pin = await pins.GetByUserIdAsync(user.Id, cancellationToken);
        if (pin is null)
            return PinAuthResult.Deny(PinDenialReason.PinNotSet);

        var now = clock.UtcNow;
        var check = pin.Check(request.PinHash, now);

        try
        {
            // Stores the wrong attempt (and the lock), or the reset after a right PIN.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DataConflictException)
        {
            // Another request changed the same PIN at the same moment. Whichever request the database accepted first
            // is the one that counts; this one is refused, so that guesses made in parallel cannot get past the limit.
            return PinAuthResult.Deny(PinDenialReason.InvalidPin);
        }

        switch (check)
        {
            case PinCheckResult.Locked:
                return PinAuthResult.Deny(PinDenialReason.Locked, pin.LockedUntil);
            case PinCheckResult.Wrong:
                return PinAuthResult.Deny(PinDenialReason.InvalidPin);
            default:
                var checkedIn = await bookings.FindCheckedInAsync(room.Id, user.Id, now, cancellationToken);
                return PinAuthResult.Grant(user, checkedIn?.Id, tickets.Issue(user.Id, id, now));
        }
    }
}

/// <summary>
/// Checks a user in at a room's terminal, after the PIN: the user's earliest booking in the room whose check-in window
/// is open. Without a matching booking the check-in is denied; nothing is ever created.
/// </summary>
public sealed class CheckInAtReaderHandler(
    IRoomRepository rooms,
    IUserRepository users,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IClock clock,
    ITerminalTicketService tickets,
    IValidator<CheckInRequest> validator)
{
    /// <param name="ticket">The ticket that the PIN entry handed out; it must be for this user at this reader.</param>
    /// <returns>
    /// A validation error, a failed result (not found) if no room has this reader, an
    /// <see cref="ErrorType.Unauthorized"/> error if the ticket does not fit, otherwise a granted or denied
    /// <see cref="CheckInResult"/>.
    /// </returns>
    public async Task<Result<CheckInResult>> HandleAsync(
        string? readerId, CheckInRequest request, string? ticket, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        if (!ReaderId.TryCreate(readerId, out var id, out _))
            return RoomErrors.ReaderNotFound(readerId);

        var now = clock.UtcNow;
        if (!tickets.IsValid(ticket, request.UserId, id, now))
            return TerminalErrors.InvalidTicket();

        var room = await rooms.GetByReaderIdAsync(id, cancellationToken);
        if (room is null)
            return RoomErrors.ReaderNotFound(readerId);
        if (!room.IsActive)
            return CheckInResult.Deny(CheckInDenialReason.RoomInactive, room.Id);

        var user = await users.GetByIdAsync(request.UserId, cancellationToken);
        if (user is null)
            return CheckInResult.Deny(CheckInDenialReason.UserUnknown, room.Id);
        if (!user.IsActive)
            return CheckInResult.Deny(CheckInDenialReason.UserInactive, room.Id, user.DisplayName);

        var candidates = await bookings.ListWithOpenCheckInWindowAsync(room.Id, user.Id, now, cancellationToken);
        if (request.BookingId is { } bookingId)
            candidates = candidates.Where(b => b.Id == bookingId).ToList();

        // With back-to-back bookings several windows can be open at once: the earliest unused booking wins.
        var toCheckIn = candidates.Where(b => b.Status == BookingStatus.Booked).MinBy(b => b.Start);
        if (toCheckIn is not null)
        {
            toCheckIn.CheckIn(now);
            await unitOfWork.SaveChangesAsync(cancellationToken, request.UserId);
            return CheckInResult.Grant(room.Id, toCheckIn.Id, user.DisplayName, toCheckIn.CheckedInAt!.Value);
        }

        var reason = candidates.Any(b => b.Status == BookingStatus.CheckedIn)
            ? CheckInDenialReason.AlreadyCheckedIn
            : CheckInDenialReason.NoActiveBooking;

        return CheckInResult.Deny(reason, room.Id, user.DisplayName);
    }
}

/// <summary>
/// Checks a user out at a room's terminal, after the PIN: their booking in the room that is checked in and not over
/// ends now, so the rest of its time is free again (see <see cref="Booking.CheckOut"/>). Leaving is not held up by an
/// inactive room or user.
/// </summary>
public sealed class CheckOutAtReaderHandler(
    IRoomRepository rooms,
    IUserRepository users,
    IBookingRepository bookings,
    IUnitOfWork unitOfWork,
    IClock clock,
    ITerminalTicketService tickets,
    IValidator<CheckOutRequest> validator)
{
    /// <param name="ticket">The ticket that the PIN entry handed out; it must be for this user at this reader.</param>
    public async Task<Result<CheckOutResult>> HandleAsync(
        string? readerId, CheckOutRequest request, string? ticket, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        if (!ReaderId.TryCreate(readerId, out var id, out _))
            return RoomErrors.ReaderNotFound(readerId);

        var now = clock.UtcNow;
        if (!tickets.IsValid(ticket, request.UserId, id, now))
            return TerminalErrors.InvalidTicket();

        var room = await rooms.GetByReaderIdAsync(id, cancellationToken);
        if (room is null)
            return RoomErrors.ReaderNotFound(readerId);

        if (await users.GetByIdAsync(request.UserId, cancellationToken) is null)
            return CheckOutResult.Deny(CheckOutDenialReason.UserUnknown, room.Id);

        var booking = await bookings.FindCheckedInAsync(room.Id, request.UserId, now, cancellationToken);
        if (booking is null)
            return CheckOutResult.Deny(CheckOutDenialReason.NotCheckedIn, room.Id);

        booking.CheckOut(now);
        await unitOfWork.SaveChangesAsync(cancellationToken, request.UserId);

        return CheckOutResult.Grant(room.Id, booking.Id, booking.CheckedOutAt!.Value);
    }
}

using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Terminals;

// ---- PIN entry (call 2 of the terminal flow) ----

/// <param name="CardId">The card that was held to the terminal.</param>
/// <param name="PinHash">SHA-256 of <c>"{cardId}:{pin}"</c> as 64 hexadecimal characters; see <c>SetPinRequest</c>.</param>
public sealed record PinAuthRequest(string CardId, string PinHash);

public enum PinDenialReason
{
    /// <summary>The PIN is wrong, or no user has this card (the two are not told apart).</summary>
    InvalidPin,

    /// <summary>Too many wrong attempts: no PIN is checked until <see cref="PinAuthResult.LockedUntil"/>.</summary>
    Locked,

    PinNotSet,
    UserInactive,
}

/// <summary>
/// Outcome of a PIN entry. After the right PIN, <see cref="Ticket"/> is what the following check-in or check-out needs;
/// <see cref="CheckedInBookingId"/> is the user's booking that is checked in here, if any (so a terminal can offer
/// check-out instead of check-in).
/// </summary>
public sealed record PinAuthResult(
    bool Granted,
    PinDenialReason? Reason,
    Guid? UserId,
    string? UserDisplayName,
    Guid? CheckedInBookingId,
    string? Ticket,
    DateTimeOffset? TicketExpiresAt,
    DateTimeOffset? LockedUntil)
{
    public static PinAuthResult Grant(User user, Guid? checkedInBookingId, TerminalTicket ticket) =>
        new(true, null, user.Id, user.DisplayName, checkedInBookingId, ticket.Value, ticket.ExpiresAt, null);

    public static PinAuthResult Deny(PinDenialReason reason, DateTimeOffset? lockedUntil = null) =>
        new(false, reason, null, null, null, null, null, lockedUntil);
}

// ---- check-in (call 4) ----

/// <param name="UserId">The user who entered the PIN.</param>
/// <param name="BookingId">Check in this booking only (for example the one just made); by default the earliest that can be.</param>
public sealed record CheckInRequest(Guid UserId, Guid? BookingId = null);

public enum CheckInDenialReason
{
    UserUnknown,
    UserInactive,
    RoomInactive,
    NoActiveBooking,
    AlreadyCheckedIn,
}

public sealed record CheckInResult(
    bool Granted,
    CheckInDenialReason? Reason,
    Guid RoomId,
    Guid? BookingId,
    string? UserDisplayName,
    DateTimeOffset? CheckedInAt)
{
    public static CheckInResult Grant(Guid roomId, Guid bookingId, string userDisplayName, DateTimeOffset checkedInAt) =>
        new(true, null, roomId, bookingId, userDisplayName, checkedInAt);

    public static CheckInResult Deny(
        CheckInDenialReason reason, Guid roomId, string? userDisplayName = null) =>
        new(false, reason, roomId, null, userDisplayName, null);
}

// ---- check-out (call 6) ----

/// <param name="UserId">The user who entered the PIN.</param>
public sealed record CheckOutRequest(Guid UserId);

public enum CheckOutDenialReason
{
    UserUnknown,
    NotCheckedIn,
}

public sealed record CheckOutResult(
    bool Granted,
    CheckOutDenialReason? Reason,
    Guid RoomId,
    Guid? BookingId,
    DateTimeOffset? CheckedOutAt)
{
    public static CheckOutResult Grant(Guid roomId, Guid bookingId, DateTimeOffset checkedOutAt) =>
        new(true, null, roomId, bookingId, checkedOutAt);

    public static CheckOutResult Deny(CheckOutDenialReason reason, Guid roomId) =>
        new(false, reason, roomId, null, null);
}

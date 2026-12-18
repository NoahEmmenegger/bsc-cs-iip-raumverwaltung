using RoomManagement.Domain.Bookings;

namespace RoomManagement.Application.Bookings;

public sealed record CreateBookingRequest(Guid UserId, DateTimeOffset Start, DateTimeOffset End);

/// <summary>Optional time window: bookings overlapping it are returned. A null bound is unbounded.</summary>
/// <param name="UserId">Keeps only this user's bookings in a room's list or the list of all; a user's own list ignores it.</param>
/// <param name="ActiveOnly">Leaves out cancelled and checked-out bookings.</param>
public sealed record ListBookingsQuery(
    DateTimeOffset? From = null, DateTimeOffset? To = null, Guid? UserId = null, bool ActiveOnly = false);

public sealed record AvailabilityQuery(DateTimeOffset From, DateTimeOffset To);

public sealed record BookingDto(
    Guid Id,
    Guid RoomId,
    Guid UserId,
    DateTimeOffset Start,
    DateTimeOffset End,
    BookingStatus Status,
    DateTimeOffset? CheckedInAt,
    DateTimeOffset? CheckedOutAt,
    DateTimeOffset CheckInOpensAt)
{
    public static BookingDto From(Booking booking) => new(
        booking.Id, booking.RoomId, booking.UserId, booking.Start, booking.End, booking.Status, booking.CheckedInAt,
        booking.CheckedOutAt, booking.CheckInOpensAt);

    public static IReadOnlyList<BookingDto> FromAll(IEnumerable<Booking> bookings) =>
        bookings.Select(From).ToList();
}

public sealed record RoomAvailabilityDto(Guid RoomId, DateTimeOffset From, DateTimeOffset To, bool IsAvailable);

/// <summary>A stretch of time in which nothing is booked.</summary>
public sealed record FreeSlotDto(DateTimeOffset Start, DateTimeOffset End);

public sealed record RoomFreeSlotsDto(Guid RoomId, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<FreeSlotDto> Slots);

using RoomManagement.Domain.Bookings;

namespace RoomManagement.Application.Bookings;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Bookings of the room that overlap the half-open range [<paramref name="from"/>, <paramref name="to"/>), ordered by
    /// start. A null bound is unbounded.
    /// </summary>
    /// <param name="userId">Only this user's bookings; null for everyone's.</param>
    /// <param name="activeOnly">
    /// Only the bookings that are still to come or running (<see cref="BookingStatus.Booked"/> and
    /// <see cref="BookingStatus.CheckedIn"/>); otherwise every status.
    /// </param>
    Task<IReadOnlyList<Booking>> ListByRoomAsync(
        Guid roomId, DateTimeOffset? from, DateTimeOffset? to, Guid? userId, bool activeOnly,
        CancellationToken cancellationToken);

    /// <summary>Same as <see cref="ListByRoomAsync"/>, for the bookings of one user across all rooms.</summary>
    Task<IReadOnlyList<Booking>> ListByUserAsync(
        Guid userId, DateTimeOffset? from, DateTimeOffset? to, bool activeOnly, CancellationToken cancellationToken);

    /// <summary>Same as <see cref="ListByRoomAsync"/>, across all rooms and users unless one is named.</summary>
    Task<IReadOnlyList<Booking>> ListAsync(
        Guid? roomId, Guid? userId, DateTimeOffset? from, DateTimeOffset? to, bool activeOnly,
        CancellationToken cancellationToken);

    /// <summary>
    /// The user's bookings in the room that are neither cancelled nor checked out and whose check-in window is open at
    /// <paramref name="now"/> (see <see cref="Booking.IsCheckInWindowOpen"/>), ordered by start.
    /// </summary>
    Task<IReadOnlyList<Booking>> ListWithOpenCheckInWindowAsync(
        Guid roomId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// The user's booking in the room that is checked in and has not ended at <paramref name="now"/>, the earliest one if
    /// there are several. A booking that is over is not found, even if its user never checked out.
    /// </summary>
    Task<Booking?> FindCheckedInAsync(
        Guid roomId, Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(Booking booking);

    /// <summary>Deletes the booking with the next save.</summary>
    void Remove(Booking booking);
}

namespace RoomManagement.Domain.Bookings;

public enum BookingStatus
{
    Booked = 0,
    CheckedIn = 1,
    Cancelled = 2,

    /// <summary>The user checked in and has left again; see <see cref="Booking.CheckOut"/>.</summary>
    CheckedOut = 3,
}

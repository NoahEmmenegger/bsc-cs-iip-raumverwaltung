using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Bookings;

public class Booking
{
    /// <summary>How long before <see cref="Start"/> a check-in is already accepted.</summary>
    public static readonly TimeSpan CheckInLeadTime = TimeSpan.FromMinutes(10);

    public Guid Id { get; private set; }
    public Guid RoomId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset Start { get; private set; }
    public DateTimeOffset End { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTimeOffset? CheckedInAt { get; private set; }
    public DateTimeOffset? CheckedOutAt { get; private set; }

    /// <summary>When the check-in window opens: <see cref="CheckInLeadTime"/> before <see cref="Start"/>.</summary>
    public DateTimeOffset CheckInOpensAt => Start - CheckInLeadTime;

    private Booking(Guid id, Guid roomId, Guid userId, DateTimeOffset start, DateTimeOffset end)
    {
        Id = id;
        RoomId = roomId;
        UserId = userId;
        Start = start;
        End = end;
        Status = BookingStatus.Booked;
    }

    public static Booking Create(Guid roomId, Guid userId, DateTimeOffset start, DateTimeOffset end)
    {
        if (roomId == Guid.Empty)
            throw new DomainException("Room id is required.");
        if (userId == Guid.Empty)
            throw new DomainException("User id is required.");
        if (end <= start)
            throw new DomainException("End must be after start.");

        return new Booking(Guid.NewGuid(), roomId, userId, start.ToUniversalTime(), end.ToUniversalTime());
    }

    /// <summary>How long the room is occupied. After an early check-out this is the time that was actually used.</summary>
    public TimeSpan Duration => End - Start;

    /// <summary>
    /// True if the room was used and the usage is over, so that it can be invoiced: a booking that was checked out, or
    /// one that was checked in and has run to its end. A booking that was never used (still booked, a no-show, or
    /// cancelled) costs nothing.
    /// </summary>
    public bool IsBillable(DateTimeOffset now) =>
        Status == BookingStatus.CheckedOut || (Status == BookingStatus.CheckedIn && End <= now);

    /// <summary>True while the booking would be accepted by a card scan at <paramref name="now"/>.</summary>
    public bool IsCheckInWindowOpen(DateTimeOffset now) => now >= CheckInOpensAt && now < End;

    public void CheckIn(DateTimeOffset now)
    {
        if (Status != BookingStatus.Booked)
            throw new InvalidStateTransitionException($"A {Status} booking cannot be checked in.");
        if (!IsCheckInWindowOpen(now))
            throw new InvalidStateTransitionException("The check-in window for this booking is not open.");

        Status = BookingStatus.CheckedIn;
        CheckedInAt = now.ToUniversalTime();
    }

    /// <summary>
    /// The user leaves. A booking that is still running ends now, so the rest of its time is free again; one that was
    /// already over keeps its end. If the user leaves before the booking began, it was never used: it is cancelled
    /// instead (an end before the start is not possible), which frees the slot as well.
    /// </summary>
    public void CheckOut(DateTimeOffset now)
    {
        if (Status != BookingStatus.CheckedIn)
            throw new InvalidStateTransitionException($"A {Status} booking cannot be checked out.");

        now = now.ToUniversalTime();
        CheckedOutAt = now;

        if (now <= Start)
        {
            Status = BookingStatus.Cancelled;
            return;
        }

        Status = BookingStatus.CheckedOut;
        if (now < End)
            End = now;
    }

    public void Cancel()
    {
        if (Status != BookingStatus.Booked)
            throw new InvalidStateTransitionException($"A {Status} booking cannot be cancelled.");

        Status = BookingStatus.Cancelled;
    }

    /// <summary>
    /// True if this booking occupies the room during any part of [<paramref name="start"/>, <paramref name="end"/>).
    /// Cancelled bookings never block a time slot; back-to-back bookings do not overlap.
    /// </summary>
    public bool Overlaps(DateTimeOffset start, DateTimeOffset end) =>
        Status != BookingStatus.Cancelled && Start < end && start < End;
}

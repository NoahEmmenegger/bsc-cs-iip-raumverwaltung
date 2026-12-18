using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Bookings;

public class BookingCheckOutTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddHours(1);

    private static Booking NewBooking() => Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, End);

    private static Booking CheckedIn(DateTimeOffset? at = null)
    {
        var booking = NewBooking();
        booking.CheckIn(at ?? Start);
        return booking;
    }

    private static Booking InState(BookingStatus status)
    {
        var booking = NewBooking();
        switch (status)
        {
            case BookingStatus.CheckedIn:
                booking.CheckIn(Start);
                break;
            case BookingStatus.Cancelled:
                booking.Cancel();
                break;
            case BookingStatus.CheckedOut:
                booking.CheckIn(Start);
                booking.CheckOut(Start.AddMinutes(10));
                break;
        }

        return booking;
    }

    [Fact]
    public void CheckInOpensAt_IsTheLeadTimeBeforeTheStart()
    {
        Assert.Equal(Start - Booking.CheckInLeadTime, NewBooking().CheckInOpensAt);
    }

    [Fact]
    public void CheckOut_WhileTheBookingRuns_EndsItNow_SoTheRestOfTheTimeIsFree()
    {
        var booking = CheckedIn();
        var now = Start.AddMinutes(20);

        booking.CheckOut(now);

        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
        Assert.Equal(now, booking.End);
        Assert.Equal(now, booking.CheckedOutAt);
        Assert.Equal(Start, booking.Start);
        Assert.Equal(Start, booking.CheckedInAt);
        Assert.True(booking.Overlaps(Start, now)); // the time that was used stays occupied
        Assert.False(booking.Overlaps(now, End)); // the rest is free again
    }

    [Fact]
    public void CheckOut_JustAfterTheStart_EndsTheBookingThen()
    {
        var booking = CheckedIn();
        var now = Start.AddTicks(1);

        booking.CheckOut(now);

        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
        Assert.Equal(now, booking.End);
        Assert.True(booking.End > booking.Start);
    }

    [Theory]
    [InlineData(0)] // the moment it ends
    [InlineData(15)]
    public void CheckOut_AtOrAfterTheEnd_KeepsTheEnd(int minutesAfterEnd)
    {
        var booking = CheckedIn();
        var now = End.AddMinutes(minutesAfterEnd);

        booking.CheckOut(now);

        Assert.Equal(BookingStatus.CheckedOut, booking.Status);
        Assert.Equal(End, booking.End);
        Assert.Equal(now, booking.CheckedOutAt);
    }

    [Theory]
    [InlineData(-3)] // left before the booking began
    [InlineData(0)] // an end at the start is not possible either
    public void CheckOut_BeforeOrAtTheStart_CancelsTheBooking_BecauseItWasNeverUsed(int minutesFromStart)
    {
        var booking = CheckedIn(Start.AddMinutes(-5));
        var now = Start.AddMinutes(minutesFromStart);

        booking.CheckOut(now);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal(End, booking.End);
        Assert.Equal(Start.AddMinutes(-5), booking.CheckedInAt);
        Assert.Equal(now, booking.CheckedOutAt);
        Assert.False(booking.Overlaps(Start, End)); // a cancelled booking frees the slot
    }

    [Fact]
    public void CheckOut_ConvertsTheTimeToUtc()
    {
        var booking = CheckedIn();

        booking.CheckOut(new DateTimeOffset(2026, 11, 2, 10, 20, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, booking.CheckedOutAt!.Value.Offset);
        Assert.Equal(TimeSpan.Zero, booking.End.Offset);
        Assert.Equal(Start.AddMinutes(20), booking.End);
    }

    [Theory]
    [InlineData(BookingStatus.Booked)]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.CheckedOut)]
    public void CheckOut_OfABookingThatIsNotCheckedIn_Throws_AndChangesNothing(BookingStatus status)
    {
        var booking = InState(status);
        var end = booking.End;
        var checkedOutAt = booking.CheckedOutAt;

        Assert.Throws<InvalidStateTransitionException>(() => booking.CheckOut(Start.AddMinutes(30)));

        Assert.Equal(status, booking.Status);
        Assert.Equal(end, booking.End);
        Assert.Equal(checkedOutAt, booking.CheckedOutAt);
    }

    [Fact]
    public void ACheckedOutBooking_CannotBeCheckedInOrCancelledAgain()
    {
        var booking = InState(BookingStatus.CheckedOut);

        Assert.Throws<InvalidStateTransitionException>(() => booking.CheckIn(Start.AddMinutes(5)));
        Assert.Throws<InvalidStateTransitionException>(() => booking.Cancel());
    }
}

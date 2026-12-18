using RoomManagement.Domain.Bookings;

namespace RoomManagement.Domain.Tests.Bookings;

/// <summary>Which bookings can be invoiced: only the ones whose room was used and whose use is over.</summary>
public class BookingBillingTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddHours(1);

    private static Booking NewBooking() => Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, End);

    [Fact]
    public void Duration_IsEndMinusStart() => Assert.Equal(TimeSpan.FromHours(1), NewBooking().Duration);

    [Fact]
    public void Duration_AfterAnEarlyCheckOut_IsTheTimeThatWasUsed()
    {
        var booking = NewBooking();
        booking.CheckIn(Start);
        booking.CheckOut(Start.AddMinutes(20));

        Assert.Equal(TimeSpan.FromMinutes(20), booking.Duration);
    }

    [Fact]
    public void IsBillable_Booked_IsNeverBillable() => Assert.False(NewBooking().IsBillable(End.AddDays(1)));

    [Fact]
    public void IsBillable_Cancelled_IsNeverBillable()
    {
        var booking = NewBooking();
        booking.Cancel();

        Assert.False(booking.IsBillable(End.AddDays(1)));
    }

    [Fact]
    public void IsBillable_CheckedIn_OnlyOnceItHasEnded()
    {
        var booking = NewBooking();
        booking.CheckIn(Start);

        Assert.False(booking.IsBillable(End.AddMinutes(-1)));
        Assert.True(booking.IsBillable(End));
    }

    [Fact]
    public void IsBillable_CheckedOut_RightAway()
    {
        var booking = NewBooking();
        booking.CheckIn(Start);
        booking.CheckOut(Start.AddMinutes(10));

        Assert.True(booking.IsBillable(Start.AddMinutes(10)));
    }

    [Fact]
    public void IsBillable_CheckedOutBeforeItBegan_WasNeverUsed()
    {
        var booking = NewBooking();
        booking.CheckIn(Start.AddMinutes(-5));
        booking.CheckOut(Start.AddMinutes(-1)); // becomes Cancelled

        Assert.False(booking.IsBillable(End.AddDays(1)));
    }
}

using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;

namespace RoomManagement.Application.Tests.Billing;

public class GetBookingCostHandlerTests : BillingTestBase
{
    private GetBookingCostHandler Handler() => new(Bookings, Rooms, Invoices, Clock);

    [Fact]
    public async Task Cost_OfABookingToCome_IsTheEstimateAtTheRoomsRate_AndNotFinal()
    {
        var user = SeedUser();
        var booking = SeedBooking(SeedPaidRoom(30m), user);

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(user), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(60, result.Value.BilledMinutes);
        Assert.Equal(30m, result.Value.Amount);
        Assert.Equal(30m, result.Value.HourlyRate);
        Assert.Equal("CHF", result.Value.Currency);
        Assert.False(result.Value.IsFinal);
        Assert.Null(result.Value.InvoiceId);
    }

    [Fact]
    public async Task Cost_AfterAnEarlyCheckOut_IsOnlyTheTimeUsed_AndFinal()
    {
        var user = SeedUser();
        var booking = SeedBooking(SeedPaidRoom(30m), user);
        booking.CheckIn(Start);
        booking.CheckOut(Start.AddMinutes(20));
        Clock.UtcNow = Start.AddMinutes(21);

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(user), Ct);

        Assert.Equal(20, result.Value.BilledMinutes);
        Assert.Equal(10m, result.Value.Amount);
        Assert.True(result.Value.IsFinal);
    }

    [Fact]
    public async Task Cost_OfACancelledBooking_IsNothing()
    {
        var user = SeedUser();
        var booking = SeedBooking(SeedPaidRoom(), user);
        booking.Cancel();

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(user), Ct);

        Assert.Equal(0m, result.Value.Amount);
        Assert.True(result.Value.IsFinal);
    }

    [Fact]
    public async Task Cost_InAFreeRoom_IsNothing()
    {
        var user = SeedUser();
        var booking = SeedBooking(SeedRoom(), user);

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(user), Ct);

        Assert.Equal(0m, result.Value.Amount);
    }

    [Fact]
    public async Task Cost_WhenInvoiced_IsWhatTheInvoiceSays_EvenIfTheRateChangedSince()
    {
        var user = SeedUser();
        var room = SeedPaidRoom(30m);
        var invoice = SeedInvoice(room, user);
        room.SetHourlyRate(100m);

        var result = await Handler().HandleAsync(invoice.BookingId, TestActors.As(user), Ct);

        Assert.Equal(30m, result.Value.HourlyRate);
        Assert.Equal(30m, result.Value.Amount);
        Assert.Equal(invoice.Id, result.Value.InvoiceId);
        Assert.True(result.Value.IsFinal);
    }

    [Fact]
    public async Task Cost_ForManagersAndAdmins_OfAnyBooking()
    {
        var booking = SeedBooking(SeedPaidRoom(), SeedUser());

        Assert.True((await Handler().HandleAsync(booking.Id, Manager, Ct)).IsSuccess);
        Assert.True((await Handler().HandleAsync(booking.Id, Admin, Ct)).IsSuccess);
    }

    [Fact]
    public async Task Cost_OfSomeoneElsesBooking_IsForbidden()
    {
        var booking = SeedBooking(SeedPaidRoom(), SeedUser());
        var other = SeedUser("other@example.com", "Other");

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(other), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    [Fact]
    public async Task Cost_WithoutALogin_NeedsOne()
    {
        var booking = SeedBooking(SeedPaidRoom(), SeedUser());

        var result = await Handler().HandleAsync(booking.Id, null, Ct);

        Assert.Equal("login_required", result.Error!.Code);
    }

    [Fact]
    public async Task Cost_UnknownBooking_IsNotFound()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), Admin, Ct);

        Assert.Equal("booking_not_found", result.Error!.Code);
    }
}

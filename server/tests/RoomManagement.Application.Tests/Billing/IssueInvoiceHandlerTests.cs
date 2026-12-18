using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;
using RoomManagement.Application.Tests;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Application.Tests.Billing;

public class IssueInvoiceHandlerTests : BillingTestBase
{
    private IssueInvoiceHandler Handler() => new(Bookings, Rooms, Invoices, UnitOfWork, Clock, Settings);

    private IssueDueInvoicesHandler DueHandler() => new(Bookings, Rooms, Invoices, UnitOfWork, Clock, Settings);

    // ---- one booking ----

    [Fact]
    public async Task Issue_ForAUsedBooking_CreatesAnOpenInvoiceAndSaves()
    {
        var user = SeedUser();
        var booking = SeedUsedBooking(SeedPaidRoom(30m), user);

        var result = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(30m, result.Value.Amount);
        Assert.Equal(60, result.Value.BilledMinutes);
        Assert.Equal(PaymentStatus.Open, result.Value.Status);
        Assert.Equal(user.Id, result.Value.UserId);
        Assert.Single(Invoices.Items);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task Issue_AfterAnEarlyCheckOut_ChargesOnlyTheTimeUsed()
    {
        var booking = SeedBooking(SeedPaidRoom(30m), SeedUser());
        booking.CheckIn(Start);
        booking.CheckOut(Start.AddMinutes(15));
        Clock.UtcNow = Start.AddMinutes(16);

        var result = await Handler().HandleAsync(booking.Id, Admin, Ct);

        Assert.Equal(15, result.Value.BilledMinutes);
        Assert.Equal(7.50m, result.Value.Amount);
    }

    [Fact]
    public async Task Issue_Twice_IsAConflict()
    {
        var booking = SeedUsedBooking(SeedPaidRoom(), SeedUser());
        await Handler().HandleAsync(booking.Id, Manager, Ct);

        var second = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.Equal("invoice_exists", second.Error!.Code);
        Assert.Single(Invoices.Items);
    }

    [Fact]
    public async Task Issue_WhenTheDatabaseSaysTheBookingWasInvoicedMeanwhile_IsAConflictToo()
    {
        var booking = SeedUsedBooking(SeedPaidRoom(), SeedUser());
        UnitOfWork.FailWith = new DataConflictException("invoice_exists", "already");

        var result = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.Equal(ErrorType.Conflict, result.Error!.Type);
        Assert.Equal("invoice_exists", result.Error.Code);
    }

    [Fact]
    public async Task Issue_WhileTheBookingStillRuns_IsRefused()
    {
        var booking = SeedBooking(SeedPaidRoom(), SeedUser());
        booking.CheckIn(Start);
        Clock.UtcNow = Start.AddMinutes(30);

        var result = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.Equal("booking_not_billable", result.Error!.Code);
        Assert.Empty(Invoices.Items);
    }

    [Fact]
    public async Task Issue_ForANoShow_IsRefused()
    {
        var booking = SeedBooking(SeedPaidRoom(), SeedUser());
        Clock.UtcNow = End.AddHours(1);

        var result = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.Equal("booking_not_billable", result.Error!.Code);
    }

    [Fact]
    public async Task Issue_InAFreeRoom_IsRefused()
    {
        var booking = SeedUsedBooking(SeedRoom(), SeedUser());

        var result = await Handler().HandleAsync(booking.Id, Manager, Ct);

        Assert.Equal("room_free_of_charge", result.Error!.Code);
    }

    [Fact]
    public async Task Issue_UnknownBooking_IsNotFound()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), Manager, Ct);

        Assert.Equal("booking_not_found", result.Error!.Code);
    }

    [Fact]
    public async Task Issue_AsAMember_IsForbidden()
    {
        var user = SeedUser();
        var booking = SeedUsedBooking(SeedPaidRoom(), user);

        var result = await Handler().HandleAsync(booking.Id, TestActors.As(user), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Empty(Invoices.Items);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task Issue_WithoutALogin_NeedsOne()
    {
        var booking = SeedUsedBooking(SeedPaidRoom(), SeedUser());

        var result = await Handler().HandleAsync(booking.Id, null, Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
    }

    // ---- everything that is due ----

    [Fact]
    public async Task IssueDue_InvoicesOnlyWhatIsBillable_AndNothingTwice()
    {
        var user = SeedUser();
        var paid = SeedPaidRoom(30m);
        var used = SeedUsedBooking(paid, user);

        var free = SeedRoom("H2.302", "reader-2");
        SeedBooking(free, user).CheckIn(Start);

        SeedBooking(paid, user, End.AddHours(1), End.AddHours(2));
        SeedBooking(paid, user, End.AddHours(3), End.AddHours(4)).Cancel();
        SeedBooking(paid, user, End.AddDays(1), End.AddDays(1).AddHours(1));

        var first = await DueHandler().HandleAsync(Manager, Ct);
        var second = await DueHandler().HandleAsync(Manager, Ct);

        Assert.True(first.IsSuccess);
        var issued = Assert.Single(first.Value.Issued);
        Assert.Equal(used.Id, issued.BookingId);
        Assert.Empty(second.Value.Issued);
        Assert.Single(Invoices.Items);
        Assert.Equal(1, UnitOfWork.SaveCount); // the second run had nothing to save
    }

    [Fact]
    public async Task IssueDue_WithNothingDue_SavesNothing()
    {
        var result = await DueHandler().HandleAsync(Manager, Ct);

        Assert.Empty(result.Value.Issued);
        Assert.Equal(0, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task IssueDue_AsAMember_IsForbidden()
    {
        var result = await DueHandler().HandleAsync(TestActors.As(SeedUser()), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }
}

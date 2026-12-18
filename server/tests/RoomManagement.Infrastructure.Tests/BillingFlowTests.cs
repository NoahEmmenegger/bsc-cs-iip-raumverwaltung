using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>Invoices against the real database: what is stored, and what the database itself refuses.</summary>
[Collection(PostgresCollection.Name)]
public class BillingFlowTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private readonly User _user = NewUser();
    private readonly Room _room = NewRoom();

    /// <summary>A booking that was checked in at its start; the test dates are in the past, so its use is over.</summary>
    private async Task<Booking> SeedUsedBookingAsync(decimal hourlyRate = 30m, DateTimeOffset? checkOutAt = null)
    {
        _room.SetHourlyRate(hourlyRate);
        var booking = NewBooking(_room, _user);
        booking.CheckIn(Start);
        if (checkOutAt is { } at)
            booking.CheckOut(at);

        await SeedAsync(_user, _room, booking);
        return booking;
    }

    private Task<Result<InvoiceDto>> IssueAsync(Guid bookingId) =>
        Run<IssueInvoiceHandler, Result<InvoiceDto>>(h => h.HandleAsync(bookingId, AsAdmin, Ct));

    private Task<List<Invoice>> AllInvoicesAsync() =>
        InScope(sp => sp.GetRequiredService<AppDbContext>().Invoices.AsNoTracking().ToListAsync(Ct));

    [Fact]
    public async Task AnIssuedInvoice_IsStoredWithItsFigures()
    {
        var booking = await SeedUsedBookingAsync(30m);

        var result = await IssueAsync(booking.Id);

        Assert.True(result.IsSuccess);
        var stored = Assert.Single(await AllInvoicesAsync());
        Assert.Equal(booking.Id, stored.BookingId);
        Assert.Equal(_user.Id, stored.UserId);
        Assert.Equal(_room.Id, stored.RoomId);
        Assert.Equal(60, stored.BilledMinutes);
        Assert.Equal(30.00m, stored.Amount);
        Assert.Equal(30.00m, stored.HourlyRate);
        Assert.Equal(PaymentStatus.Open, stored.Status);
        Assert.Equal(Start, stored.PeriodStart);
        Assert.Equal(End, stored.PeriodEnd);
    }

    [Fact]
    public async Task AnAmountWithRappen_SurvivesTheRoundTripExactly()
    {
        var booking = await SeedUsedBookingAsync(25m, checkOutAt: Start.AddMinutes(7));

        await IssueAsync(booking.Id);

        Assert.Equal(2.92m, Assert.Single(await AllInvoicesAsync()).Amount);
    }

    [Fact]
    public async Task ARateChangeAfterwards_DoesNotTouchAnInvoiceThatExists()
    {
        var booking = await SeedUsedBookingAsync(30m);
        await IssueAsync(booking.Id);

        await InScope(async sp =>
        {
            var room = await sp.GetRequiredService<AppDbContext>().Rooms.FirstAsync(Ct);
            room.SetHourlyRate(99m);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Equal(30.00m, Assert.Single(await AllInvoicesAsync()).Amount);
    }

    [Fact]
    public async Task APaymentStatus_IsStored()
    {
        var booking = await SeedUsedBookingAsync();
        var invoice = (await IssueAsync(booking.Id)).Value;

        await Run<ChangePaymentStatusHandler, Result<InvoiceDto>>(h => h.MarkPaidAsync(invoice.Id, AsAdmin, Ct));

        var stored = Assert.Single(await AllInvoicesAsync());
        Assert.Equal(PaymentStatus.Paid, stored.Status);
        Assert.NotNull(stored.PaidAt);
    }

    [Fact]
    public async Task IssuingTwice_IsRefusedByTheHandler()
    {
        var booking = await SeedUsedBookingAsync();
        await IssueAsync(booking.Id);

        var second = await IssueAsync(booking.Id);

        Assert.Equal("invoice_exists", second.Error!.Code);
        Assert.Single(await AllInvoicesAsync());
    }

    [Fact]
    public async Task TwoInvoicesForOneBooking_AreRefusedByTheDatabase_EvenWhenTheHandlerIsBypassed()
    {
        var booking = await SeedUsedBookingAsync();
        var now = DateTimeOffset.UtcNow;

        // Both requests loaded the booking before either had saved, which is what a race looks like.
        var exception = await Assert.ThrowsAsync<DataConflictException>(() => InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            db.Invoices.Add(Invoice.Issue(booking, 30m, now, 1));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
            db.Invoices.Add(Invoice.Issue(booking, 30m, now, 2));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }));

        Assert.Equal("invoice_exists", exception.Code);
    }

    [Fact]
    public async Task ABookingWithAnInvoice_CannotBeDeleted()
    {
        var booking = await SeedUsedBookingAsync();
        await IssueAsync(booking.Id);

        var exception = await Assert.ThrowsAsync<DataConflictException>(() =>
            Run<RoomManagement.Application.Bookings.DeleteBookingHandler, Result>(h => h.HandleAsync(booking.Id, AsAdmin, Ct)));

        Assert.Equal("booking_invoiced", exception.Code);
        Assert.Single(await AllInvoicesAsync());
    }

    [Fact]
    public async Task IssueDue_InvoicesEveryUsedBookingOnce()
    {
        var first = await SeedUsedBookingAsync(30m);
        var second = NewBooking(_room, _user, End.AddHours(1), End.AddHours(2));
        second.CheckIn(End.AddHours(1));
        var unused = NewBooking(_room, _user, End.AddHours(3), End.AddHours(4));
        await SeedAsync(second, unused);

        var run = await Run<IssueDueInvoicesHandler, Result<IssueDueInvoicesResultDto>>(h => h.HandleAsync(AsAdmin, Ct));
        var again = await Run<IssueDueInvoicesHandler, Result<IssueDueInvoicesResultDto>>(h => h.HandleAsync(AsAdmin, Ct));

        Assert.Equal(
            new[] { first.Id, second.Id }.Order(), run.Value.Issued.Select(i => i.BookingId).Order());
        Assert.Empty(again.Value.Issued);
        Assert.Equal(2, (await AllInvoicesAsync()).Count);
    }

    [Fact]
    public async Task Invoices_AreNumberedOneAfterTheOther_ByTheDatabase()
    {
        var first = await SeedUsedBookingAsync(30m);
        var second = NewBooking(_room, _user, End.AddHours(1), End.AddHours(2));
        second.CheckIn(End.AddHours(1));
        await SeedAsync(second);

        var one = (await IssueAsync(first.Id)).Value;
        var two = (await IssueAsync(second.Id)).Value;

        var year = DateTimeOffset.UtcNow.Year;
        Assert.Equal($"{year}-00001", one.Number);
        Assert.Equal($"{year}-00002", two.Number);
        Assert.Equal(one.IssuedAt.AddDays(30), one.DueAt);
        Assert.Equal(0m, one.VatRate);
    }

    [Fact]
    public async Task TheDatabaseRefusesANegativeAmount()
    {
        var booking = await SeedUsedBookingAsync();
        await IssueAsync(booking.Id);

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlRawAsync("UPDATE invoices SET amount = -1", Ct);
        }));

        Assert.Equal("ck_invoices_amount_not_negative", exception.ConstraintName);
    }

    [Fact]
    public async Task TheDatabaseRefusesANegativeHourlyRate()
    {
        await SeedAsync(_room);

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => InScope(sp =>
            sp.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync("UPDATE rooms SET hourly_rate = -1", Ct)));

        Assert.Equal("ck_rooms_hourly_rate_not_negative", exception.ConstraintName);
    }

    [Fact]
    public async Task ARoomRate_IsStoredWithRappen()
    {
        _room.SetHourlyRate(12.35m);
        await SeedAsync(_room);

        var stored = await InScope(sp =>
            sp.GetRequiredService<AppDbContext>().Rooms.AsNoTracking().Select(r => r.HourlyRate).SingleAsync(Ct));

        Assert.Equal(12.35m, stored);
    }
}

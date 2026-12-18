using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Auditing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>
/// The activity log, against the real database: every relevant change is logged when it is saved, nothing else is, and
/// the log cannot be changed afterwards.
/// </summary>
[Collection(PostgresCollection.Name)]
public class ActivityLogTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private readonly User _user = NewUser();
    private readonly Room _room = NewRoom();

    private Task<List<ActivityLogEntry>> LogAsync() => InScope(sp =>
        sp.GetRequiredService<AppDbContext>().ActivityLog.AsNoTracking().OrderBy(e => e.OccurredAt).ThenBy(e => e.Action).ToListAsync(Ct));

    private async Task<List<string>> ActionsAsync() => (await LogAsync()).Select(e => e.Action).ToList();

    /// <summary>Loads the booking, changes it and saves, the way the handlers do.</summary>
    private Task ChangeBookingAsync(Guid id, Action<Booking> change) => InScope(async sp =>
    {
        var booking = await sp.GetRequiredService<IBookingRepository>().GetByIdAsync(id, Ct);
        change(booking!);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    private async Task<Booking> SeedBookingAsync(DateTimeOffset? start = null, DateTimeOffset? end = null)
    {
        var booking = NewBooking(_room, _user, start, end);
        await SeedAsync(_user, _room, booking);
        return booking;
    }

    // ---- bookings ----

    [Fact]
    public async Task CreatingABooking_IsLogged_WithWhoAndWhere()
    {
        await SeedAsync(_user, _room);

        var created = await Run<CreateBookingHandler, Result<BookingDto>>(h => h.HandleAsync(
            _room.Id, new CreateBookingRequest(_user.Id, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow.AddDays(1).AddHours(1)),
            AsAdmin, Ct));

        var entry = Assert.Single(await LogAsync());
        Assert.Equal("booking.created", entry.Action);
        Assert.Equal("Booking", entry.EntityType);
        Assert.Equal(created.Value.Id.ToString(), entry.EntityId);
        Assert.Contains(_room.Id.ToString(), entry.Details);
        Assert.Contains(_user.Id.ToString(), entry.Details);
        Assert.True(entry.OccurredAt > DateTimeOffset.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task TheLifeOfABooking_IsLoggedStepByStep()
    {
        var booking = await SeedBookingAsync();

        await ChangeBookingAsync(booking.Id, b => b.CheckIn(Start));
        await ChangeBookingAsync(booking.Id, b => b.CheckOut(Start.AddMinutes(20)));

        var log = await LogAsync();
        Assert.Equal(["booking.checked_in", "booking.checked_out"], log.Select(e => e.Action));
        Assert.All(log, e => Assert.Equal(booking.Id.ToString(), e.EntityId));
        Assert.Contains("CheckedIn to CheckedOut", log[1].Details);
        Assert.Contains("end moved from 2026-11-02 10:00 UTC to 2026-11-02 09:20 UTC", log[1].Details);
    }

    [Fact]
    public async Task ACancelledBooking_IsLogged()
    {
        var booking = await SeedBookingAsync();

        await ChangeBookingAsync(booking.Id, b => b.Cancel());

        Assert.Equal(["booking.cancelled"], await ActionsAsync());
    }

    [Fact]
    public async Task ADeletedBooking_IsLogged_AndTheEntryOutlivesIt()
    {
        var booking = await SeedBookingAsync();

        var result = await Run<DeleteBookingHandler, Result>(h => h.HandleAsync(booking.Id, AsAdmin, Ct));

        Assert.True(result.IsSuccess);
        var entry = Assert.Single(await LogAsync());
        Assert.Equal("booking.deleted", entry.Action);
        Assert.Equal(booking.Id.ToString(), entry.EntityId);
    }

    [Fact]
    public async Task ASaveThatChangesNothing_LogsNothing()
    {
        var booking = await SeedBookingAsync();

        await ChangeBookingAsync(booking.Id, _ => { });

        Assert.Empty(await LogAsync());
    }

    [Fact]
    public async Task ARefusedSave_LeavesNoEntryBehind()
    {
        await SeedAsync(_user, _room);
        var request = new CreateBookingRequest(_user.Id, DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow.AddDays(1).AddHours(1));
        await Run<CreateBookingHandler, Result<BookingDto>>(h => h.HandleAsync(_room.Id, request, AsAdmin, Ct));

        // The database refuses the overlap when it is saved: neither the booking nor its log entry is stored.
        await Assert.ThrowsAsync<DataConflictException>(() => InScope(async sp =>
        {
            sp.GetRequiredService<IBookingRepository>().Add(
                Booking.Create(_room.Id, _user.Id, request.Start.AddMinutes(10), request.End));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }));

        Assert.Equal(["booking.created"], await ActionsAsync());
    }

    // ---- invoices ----

    [Fact]
    public async Task IssuingAndPayingAnInvoice_AreLogged()
    {
        _room.SetHourlyRate(30m);
        var booking = NewBooking(_room, _user);
        booking.CheckIn(Start);
        await SeedAsync(_user, _room, booking);

        var invoice = (await Run<IssueInvoiceHandler, Result<InvoiceDto>>(h => h.HandleAsync(booking.Id, AsAdmin, Ct))).Value;
        await Run<ChangePaymentStatusHandler, Result<InvoiceDto>>(h => h.MarkPaidAsync(invoice.Id, AsAdmin, Ct));
        await Run<ChangePaymentStatusHandler, Result<InvoiceDto>>(h => h.ReopenAsync(invoice.Id, AsAdmin, Ct));
        await Run<ChangePaymentStatusHandler, Result<InvoiceDto>>(h => h.CancelAsync(invoice.Id, AsAdmin, Ct));

        var invoiceLog = (await LogAsync()).Where(e => e.EntityType == "Invoice").ToList();
        Assert.Equal(
            ["invoice.issued", "invoice.paid", "invoice.reopened", "invoice.cancelled"],
            invoiceLog.OrderBy(e => e.OccurredAt).Select(e => e.Action));
        Assert.All(invoiceLog, e => Assert.Equal(invoice.Id.ToString(), e.EntityId));
        Assert.Contains(invoice.Number, invoiceLog.First(e => e.Action == "invoice.issued").Details);
        Assert.Contains("CHF 30.00", invoiceLog.First(e => e.Action == "invoice.issued").Details);
    }

    // ---- rooms and users ----

    [Fact]
    public async Task RoomChanges_AreLogged_EachByItsOwnAction()
    {
        await SeedAsync(_room);

        await InScope(async sp =>
        {
            var room = await sp.GetRequiredService<AppDbContext>().Rooms.FirstAsync(Ct);
            room.SetHourlyRate(40m);
            room.Deactivate();
            room.AssignReader(ReaderId.Create("reader-9"));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var actions = (await ActionsAsync()).Order().ToList();
        Assert.Equal(["room.deactivated", "room.rate_changed", "room.reader_changed"], actions);
        Assert.Contains("0.00 to 40.00", (await LogAsync()).Single(e => e.Action == "room.rate_changed").Details);
    }

    [Fact]
    public async Task ANewRoomAndANewUser_AreLogged()
    {
        await InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            db.Rooms.Add(_room);
            db.Users.Add(_user);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Equal(["room.created", "user.created"], (await ActionsAsync()).Order());
    }

    [Fact]
    public async Task UserChanges_AreLogged_WithoutTheCardNumber()
    {
        await SeedAsync(_user);

        await InScope(async sp =>
        {
            var user = await sp.GetRequiredService<AppDbContext>().Users.FirstAsync(Ct);
            user.Update("Jan", UserRole.FacilityManager);
            user.AssignCard(CardId.Create("04A1B2C3"));
            user.Deactivate();
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var log = await LogAsync();
        Assert.Equal(["user.card_assigned", "user.deactivated", "user.role_changed"], log.Select(e => e.Action).Order());
        Assert.DoesNotContain(log, e => e.Details!.Contains("04A1B2C3"));
        Assert.Contains("Member to FacilityManager", log.Single(e => e.Action == "user.role_changed").Details);
    }

    [Fact]
    public async Task ChangesToSecrets_AreNotLogged()
    {
        await SeedAsync(_user);

        await InScope(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            db.UserPins.Add(RoomManagement.Domain.Authentication.UserPin.Create(_user.Id, new string('a', 64), DateTimeOffset.UtcNow));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Empty(await LogAsync());
    }

    // ---- the log itself ----

    [Fact]
    public async Task TheLog_CannotBeChanged()
    {
        var booking = await SeedBookingAsync();
        await ChangeBookingAsync(booking.Id, b => b.Cancel());

        var exception = await Assert.ThrowsAsync<PostgresException>(() => InScope(sp =>
            sp.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync("UPDATE activity_log SET action = 'x'", Ct)));

        Assert.Contains("append-only", exception.MessageText);
        Assert.Equal(["booking.cancelled"], await ActionsAsync());
    }

    [Fact]
    public async Task TheLog_CannotBeEmptied()
    {
        var booking = await SeedBookingAsync();
        await ChangeBookingAsync(booking.Id, b => b.Cancel());

        var exception = await Assert.ThrowsAsync<PostgresException>(() => InScope(sp =>
            sp.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync("DELETE FROM activity_log", Ct)));

        Assert.Contains("append-only", exception.MessageText);
        Assert.Single(await LogAsync());
    }
}

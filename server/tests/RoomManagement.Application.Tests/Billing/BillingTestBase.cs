using RoomManagement.Application.Authentication;
using RoomManagement.Application.Billing;
using RoomManagement.Application.Tests.Bookings;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests.Billing;

public abstract class BillingTestBase : BookingTestBase
{
    protected FakeInvoiceRepository Invoices { get; } = new();
    protected FakeInvoicePdfRenderer Renderer { get; } = new();
    protected BillingSettings Settings { get; } = new();

    protected Actor Manager { get; }
    protected Actor Admin => TestActors.Admin;

    protected BillingTestBase()
    {
        var manager = User.Create("frida@example.com", "Frida", UserRole.FacilityManager, Start);
        Users.Add(manager);
        Manager = TestActors.As(manager);
    }

    protected Room SeedPaidRoom(decimal hourlyRate = 30m)
    {
        var room = SeedRoom();
        room.SetHourlyRate(hourlyRate);
        return room;
    }

    /// <summary>A booking of [Start, End) that was checked in at its start; the clock moves past its end.</summary>
    protected Booking SeedUsedBooking(Room room, User user)
    {
        var booking = SeedBooking(room, user);
        booking.CheckIn(Start);
        Clock.UtcNow = End.AddMinutes(5);
        return booking;
    }

    /// <summary>An invoice for the booking as of now, with the next free number; it is not added to the repository.</summary>
    protected Invoice IssueFor(Booking booking, decimal hourlyRate) =>
        Invoice.Issue(booking, hourlyRate, Clock.UtcNow, Invoices.NextSequenceAsync(Ct).Result);

    protected Invoice SeedInvoice(Room room, User user)
    {
        var invoice = IssueFor(SeedUsedBooking(room, user), room.HourlyRate);
        Invoices.Items.Add(invoice);
        return invoice;
    }
}

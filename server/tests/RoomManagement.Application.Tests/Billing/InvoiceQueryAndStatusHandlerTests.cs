using RoomManagement.Application.Billing;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Tests.Billing;

public class InvoiceQueryAndStatusHandlerTests : BillingTestBase
{
    private GetInvoiceHandler GetHandler() => new(Invoices);

    private ListInvoicesHandler ListHandler() => new(Invoices, new ListInvoicesQueryValidator());

    private ChangePaymentStatusHandler StatusHandler() => new(Invoices, UnitOfWork, Clock);

    private GetInvoicePdfHandler PdfHandler() => new(Invoices, Rooms, Users, Renderer);

    // ---- get ----

    [Fact]
    public async Task Get_ByTheUserItIsAddressedTo_Works()
    {
        var user = SeedUser();
        var invoice = SeedInvoice(SeedPaidRoom(), user);

        var result = await GetHandler().HandleAsync(invoice.Id, TestActors.As(user), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(invoice.Number, result.Value.Number);
    }

    [Fact]
    public async Task Get_ByAManager_Works()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());

        Assert.True((await GetHandler().HandleAsync(invoice.Id, Manager, Ct)).IsSuccess);
    }

    [Fact]
    public async Task Get_SomeoneElsesInvoice_IsForbidden()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());
        var other = SeedUser("other@example.com", "Other");

        var result = await GetHandler().HandleAsync(invoice.Id, TestActors.As(other), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    [Fact]
    public async Task Get_WithoutALogin_NeedsOne_EvenForAnUnknownInvoice()
    {
        var result = await GetHandler().HandleAsync(Guid.NewGuid(), null, Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
    }

    [Fact]
    public async Task Get_Unknown_IsNotFound()
    {
        var result = await GetHandler().HandleAsync(Guid.NewGuid(), Admin, Ct);

        Assert.Equal("invoice_not_found", result.Error!.Code);
    }

    // ---- list ----

    [Fact]
    public async Task List_ForAMember_ShowsOnlyTheirOwn()
    {
        var jan = SeedUser();
        var other = SeedUser("other@example.com", "Other");
        var room = SeedPaidRoom();
        var mine = SeedInvoice(room, jan);
        Invoices.Items.Add(IssueFor(SeedOtherUsedBooking(room, other), room.HourlyRate));

        var result = await ListHandler().HandleAsync(new ListInvoicesQuery(), TestActors.As(jan), Ct);

        var only = Assert.Single(result.Value);
        Assert.Equal(mine.Id, only.Id);
    }

    [Fact]
    public async Task List_ForAMember_AskingForSomeoneElse_IsForbidden()
    {
        var jan = SeedUser();
        var other = SeedUser("other@example.com", "Other");

        var result = await ListHandler().HandleAsync(new ListInvoicesQuery(other.Id), TestActors.As(jan), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    [Fact]
    public async Task List_ForAManager_ShowsEverything_AndFiltersByUserAndStatus()
    {
        var jan = SeedUser();
        var other = SeedUser("other@example.com", "Other");
        var room = SeedPaidRoom();
        var janInvoice = SeedInvoice(room, jan);
        var otherInvoice = IssueFor(SeedOtherUsedBooking(room, other), room.HourlyRate);
        otherInvoice.MarkPaid(Clock.UtcNow);
        Invoices.Items.Add(otherInvoice);

        var all = await ListHandler().HandleAsync(new ListInvoicesQuery(), Manager, Ct);
        var ofJan = await ListHandler().HandleAsync(new ListInvoicesQuery(jan.Id), Manager, Ct);
        var paid = await ListHandler().HandleAsync(new ListInvoicesQuery(Status: PaymentStatus.Paid), Admin, Ct);

        Assert.Equal(2, all.Value.Count);
        Assert.Equal(janInvoice.Id, Assert.Single(ofJan.Value).Id);
        Assert.Equal(otherInvoice.Id, Assert.Single(paid.Value).Id);
    }

    [Fact]
    public async Task List_WithoutALogin_NeedsOne()
    {
        var result = await ListHandler().HandleAsync(new ListInvoicesQuery(), null, Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
    }

    [Fact]
    public async Task List_UnknownStatus_IsAValidationError()
    {
        var result = await ListHandler().HandleAsync(new ListInvoicesQuery(Status: (PaymentStatus)99), Admin, Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    // ---- payment status ----

    [Fact]
    public async Task MarkPaid_RecordsTheTimeAndSaves()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());
        Clock.UtcNow = Clock.UtcNow.AddDays(2);

        var result = await StatusHandler().MarkPaidAsync(invoice.Id, Manager, Ct);

        Assert.Equal(PaymentStatus.Paid, result.Value.Status);
        Assert.Equal(Clock.UtcNow, result.Value.PaidAt);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task MarkPaid_Twice_IsAConflict()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());
        await StatusHandler().MarkPaidAsync(invoice.Id, Manager, Ct);

        var result = await StatusHandler().MarkPaidAsync(invoice.Id, Manager, Ct);

        Assert.Equal("invoice_invalid_state", result.Error!.Code);
        Assert.Equal(1, UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task Reopen_TakesBackAPayment()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());
        await StatusHandler().MarkPaidAsync(invoice.Id, Manager, Ct);

        var result = await StatusHandler().ReopenAsync(invoice.Id, Manager, Ct);

        Assert.Equal(PaymentStatus.Open, result.Value.Status);
        Assert.Null(result.Value.PaidAt);
    }

    [Fact]
    public async Task Cancel_WithdrawsTheInvoice_ButNotAPaidOne()
    {
        var open = SeedInvoice(SeedPaidRoom(), SeedUser());
        var paid = IssueFor(SeedOtherUsedBooking(Rooms.Items[0], SeedUser("p@example.com", "P")), 30m);
        paid.MarkPaid(Clock.UtcNow);
        Invoices.Items.Add(paid);

        var cancelled = await StatusHandler().CancelAsync(open.Id, Admin, Ct);
        var refused = await StatusHandler().CancelAsync(paid.Id, Admin, Ct);

        Assert.Equal(PaymentStatus.Cancelled, cancelled.Value.Status);
        Assert.Equal("invoice_invalid_state", refused.Error!.Code);
    }

    [Fact]
    public async Task ChangeStatus_AsTheUserOfTheInvoice_IsForbidden()
    {
        var user = SeedUser();
        var invoice = SeedInvoice(SeedPaidRoom(), user);

        var result = await StatusHandler().MarkPaidAsync(invoice.Id, TestActors.As(user), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Equal(PaymentStatus.Open, invoice.Status);
    }

    [Fact]
    public async Task ChangeStatus_Unknown_IsNotFound()
    {
        var result = await StatusHandler().MarkPaidAsync(Guid.NewGuid(), Manager, Ct);

        Assert.Equal("invoice_not_found", result.Error!.Code);
    }

    // ---- pdf ----

    [Fact]
    public async Task Pdf_PrintsTheInvoiceWithRoomAndCustomer()
    {
        var user = SeedUser("jan@example.com", "Jan Walker");
        var invoice = SeedInvoice(SeedPaidRoom(), user);

        var result = await PdfHandler().HandleAsync(invoice.Id, TestActors.As(user), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal($"Rechnung-{invoice.Number}.pdf", result.Value.FileName);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(result.Value.Content));
        Assert.Equal("Jan Walker", Renderer.Last!.CustomerName);
        Assert.Equal("jan@example.com", Renderer.Last.CustomerEmail);
        Assert.Equal("H2.301", Renderer.Last.RoomName);
    }

    [Fact]
    public async Task Pdf_OfSomeoneElsesInvoice_IsForbidden_AndNothingIsPrinted()
    {
        var invoice = SeedInvoice(SeedPaidRoom(), SeedUser());
        var other = SeedUser("other@example.com", "Other");

        var result = await PdfHandler().HandleAsync(invoice.Id, TestActors.As(other), Ct);

        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Null(Renderer.Last);
    }

    [Fact]
    public async Task Pdf_WithoutALogin_NeedsOne()
    {
        var result = await PdfHandler().HandleAsync(Guid.NewGuid(), null, Ct);

        Assert.Equal(ErrorType.Unauthorized, result.Error!.Type);
    }

    [Fact]
    public async Task Pdf_Unknown_IsNotFound()
    {
        var result = await PdfHandler().HandleAsync(Guid.NewGuid(), Admin, Ct);

        Assert.Equal("invoice_not_found", result.Error!.Code);
    }

    private RoomManagement.Domain.Bookings.Booking SeedOtherUsedBooking(
        RoomManagement.Domain.Rooms.Room room, RoomManagement.Domain.Users.User user)
    {
        // A later slot than SeedUsedBooking's, so that the two do not overlap in the same room.
        var start = End.AddHours(2);
        var booking = SeedBooking(room, user, start, start.AddHours(1));
        booking.CheckIn(start);
        Clock.UtcNow = start.AddHours(1).AddMinutes(5);
        return booking;
    }
}

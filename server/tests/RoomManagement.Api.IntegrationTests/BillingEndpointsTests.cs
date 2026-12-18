using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Usage costs, invoices as PDF and their payment status.</summary>
[Collection(ApiCollection.Name)]
public class BillingEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly DateTimeOffset Past = new(2020, 1, 6, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Future = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private async Task SetRateAsync(Guid roomId, decimal hourlyRate)
    {
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/rooms/{roomId}/rate", new { hourlyRate }, Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A booking that was used and is over, put straight into the database (the API does not book the past).</summary>
    private async Task<Guid> SeedUsedBookingAsync(Guid roomId, Guid userId, TimeSpan? usedFor = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = Booking.Create(roomId, userId, Past, Past.AddHours(1));
        booking.CheckIn(Past);
        if (usedFor is { } used)
            booking.CheckOut(Past + used);

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    private async Task<InvoiceDto> IssueAsync(Guid bookingId)
    {
        var response = await Client.PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith($"/invoices/{(await ReadAsync<InvoiceDto>(response)).Id}", response.Headers.Location!.AbsolutePath);
        return await ReadAsync<InvoiceDto>(await Client.GetAsync(response.Headers.Location));
    }

    // ---- rate ----

    [Fact]
    public async Task SetRate_ChangesTheRoom()
    {
        var room = await CreateRoomAsync();
        Assert.Equal(0m, room.HourlyRate);

        await SetRateAsync(room.Id, 35.5m);

        var read = await ReadAsync<RoomManagement.Application.Rooms.RoomDto>(await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}"));
        Assert.Equal(35.5m, read.HourlyRate);
    }

    [Fact]
    public async Task SetRate_Negative_IsABadRequest()
    {
        var room = await CreateRoomAsync();

        var response = await Client.PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/rate", new { hourlyRate = -5 }, Json);

        await AssertValidationProblemAsync(response);
    }

    [Fact]
    public async Task SetRate_AsAMember_IsForbidden_AndWithoutALogin_Unauthorized()
    {
        var room = await CreateRoomAsync();
        var (member, _) = await RegisterAsync();

        var asMember = await member.PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/rate", new { hourlyRate = 5 }, Json);
        var anonymous = await NewClient().PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/rate", new { hourlyRate = 5 }, Json);

        await AssertProblemAsync(asMember, HttpStatusCode.Forbidden);
        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SetRate_UnknownRoom_IsNotFound()
    {
        var response = await Client.PutAsJsonAsync($"{ApiRoot}/rooms/{Guid.NewGuid()}/rate", new { hourlyRate = 5 }, Json);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "room_not_found");
    }

    // ---- cost ----

    [Fact]
    public async Task Cost_OfABookingToCome_IsAnEstimate()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync();
        var booking = await CreateBookingAsync(room.Id, session.User.Id, Future, Future.AddMinutes(90));

        var cost = await ReadAsync<BookingCostDto>(await member.GetAsync($"{ApiRoot}/bookings/{booking.Id}/cost"));

        Assert.Equal(90, cost.BilledMinutes);
        Assert.Equal(45m, cost.Amount);
        Assert.Equal("CHF", cost.Currency);
        Assert.False(cost.IsFinal);
    }

    [Fact]
    public async Task Cost_OfSomeoneElsesBooking_IsForbidden()
    {
        var room = await CreateRoomAsync();
        var booking = await CreateBookingAsync(room.Id, (await CreateUserAsync()).Id, Future, Future.AddHours(1));
        var (stranger, _) = await RegisterAsync("other@example.com", "Other");

        await AssertProblemAsync(await stranger.GetAsync($"{ApiRoot}/bookings/{booking.Id}/cost"), HttpStatusCode.Forbidden);
    }

    // ---- issuing ----

    [Fact]
    public async Task Issue_CreatesTheInvoice_WhichTheUserCanRead()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync();
        var bookingId = await SeedUsedBookingAsync(room.Id, session.User.Id);

        var invoice = await IssueAsync(bookingId);

        Assert.Equal(30m, invoice.Amount);
        Assert.Equal(PaymentStatus.Open, invoice.Status);
        Assert.Equal(session.User.Id, invoice.UserId);
        var own = await ReadAsync<InvoiceDto>(await member.GetAsync($"{ApiRoot}/invoices/{invoice.Id}"));
        Assert.Equal(invoice.Number, own.Number);
        var cost = await ReadAsync<BookingCostDto>(await member.GetAsync($"{ApiRoot}/bookings/{bookingId}/cost"));
        Assert.Equal(invoice.Id, cost.InvoiceId);
    }

    [Fact]
    public async Task Issue_AfterAnEarlyCheckOut_ChargesOnlyWhatWasUsed()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 60m);
        var user = await CreateUserAsync();
        var bookingId = await SeedUsedBookingAsync(room.Id, user.Id, TimeSpan.FromMinutes(10));

        var invoice = await IssueAsync(bookingId);

        Assert.Equal(10, invoice.BilledMinutes);
        Assert.Equal(10m, invoice.Amount);
    }

    [Fact]
    public async Task Issue_TwiceForTheSameBooking_IsAConflict()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var bookingId = await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id);
        await IssueAsync(bookingId);

        var second = await Client.PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);

        await AssertProblemAsync(second, HttpStatusCode.Conflict, "invoice_exists");
    }

    [Fact]
    public async Task Issue_ForABookingToCome_IsAConflict()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var booking = await CreateBookingAsync(room.Id, (await CreateUserAsync()).Id, Future, Future.AddHours(1));

        var response = await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/invoice", null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_not_billable");
    }

    [Fact]
    public async Task Issue_InAFreeRoom_IsAConflict()
    {
        var room = await CreateRoomAsync();
        var bookingId = await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id);

        var response = await Client.PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "room_free_of_charge");
    }

    [Fact]
    public async Task Issue_AsTheMemberWhoseBookingItIs_IsForbidden_AndAsAManager_Works()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync();
        var bookingId = await SeedUsedBookingAsync(room.Id, session.User.Id);
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");

        var asMember = await member.PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);
        var anonymous = await NewClient().PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);
        var asManager = await manager.PostAsync($"{ApiRoot}/bookings/{bookingId}/invoice", null);

        await AssertProblemAsync(asMember, HttpStatusCode.Forbidden);
        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized);
        Assert.Equal(HttpStatusCode.Created, asManager.StatusCode);
    }

    [Fact]
    public async Task IssueDue_InvoicesWhatIsDue_AndNothingTwice()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var user = await CreateUserAsync();
        var bookingId = await SeedUsedBookingAsync(room.Id, user.Id);

        var first = await ReadAsync<IssueDueInvoicesResultDto>(await Client.PostAsync($"{ApiRoot}/invoices/issue-due", null));
        var second = await ReadAsync<IssueDueInvoicesResultDto>(await Client.PostAsync($"{ApiRoot}/invoices/issue-due", null));

        Assert.Equal(bookingId, Assert.Single(first.Issued).BookingId);
        Assert.Empty(second.Issued);
    }

    // ---- reading ----

    [Fact]
    public async Task List_ShowsAMemberOnlyTheirOwn_AndAManagerEverything()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync();
        var other = await CreateUserAsync("other@example.com", "Other");
        await IssueAsync(await SeedUsedBookingAsync(room.Id, session.User.Id));
        await IssueAsync(await SeedUsedBookingAsyncLater(room.Id, other.Id));

        var own = await ReadAsync<List<InvoiceDto>>(await member.GetAsync($"{ApiRoot}/invoices"));
        var all = await ReadAsync<List<InvoiceDto>>(await Client.GetAsync($"{ApiRoot}/invoices"));
        var ofOther = await member.GetAsync($"{ApiRoot}/invoices?userId={other.Id}");

        Assert.Equal(session.User.Id, Assert.Single(own).UserId);
        Assert.Equal(2, all.Count);
        await AssertProblemAsync(ofOther, HttpStatusCode.Forbidden);
    }

    private async Task<Guid> SeedUsedBookingAsyncLater(Guid roomId, Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var booking = Booking.Create(roomId, userId, Past.AddHours(3), Past.AddHours(4));
        booking.CheckIn(Past.AddHours(3));
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    [Fact]
    public async Task Get_SomeoneElsesInvoice_IsForbidden_AndAnUnknownOneNotFound()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id));
        var (stranger, _) = await RegisterAsync("other@example.com", "Other");

        await AssertProblemAsync(await stranger.GetAsync($"{ApiRoot}/invoices/{invoice.Id}"), HttpStatusCode.Forbidden);
        await AssertProblemAsync(
            await Client.GetAsync($"{ApiRoot}/invoices/{Guid.NewGuid()}"), HttpStatusCode.NotFound, "invoice_not_found");
        await AssertProblemAsync(await NewClient().GetAsync($"{ApiRoot}/invoices/{invoice.Id}"), HttpStatusCode.Unauthorized);
    }

    // ---- pdf ----

    [Fact]
    public async Task Pdf_IsAPdfFileWithTheInvoiceOnIt()
    {
        var room = await CreateRoomAsync("Raum Süd");
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync("jan@example.com", "Jan Müller");
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, session.User.Id));

        var response = await member.GetAsync($"{ApiRoot}/invoices/{invoice.Id}/pdf");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"Rechnung-{invoice.Number}.pdf", response.Content.Headers.ContentDisposition?.FileName);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains(invoice.Number, text);
        Assert.Contains("Raum Süd", text);
        Assert.Contains("Jan Müller", text);
        Assert.Contains("30.00", text);
        Assert.Contains("offen", text);
        Assert.Contains("Empfangsschein", text);
        Assert.Contains("Zahlteil", text);
        Assert.Contains("CH93 0076 2011 6238 5295 7", text);
    }

    [Fact]
    public async Task Invoice_CarriesTheDueDateAndTheVatRate_AndNoPaymentSlipOnceItIsPaid()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id));
        Assert.Equal(invoice.IssuedAt.AddDays(30), invoice.DueAt);
        Assert.Equal(0m, invoice.VatRate);
        Assert.Equal(0m, invoice.VatAmount);

        await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/pay", null);
        var paid = Encoding.Latin1.GetString(await (await Client.GetAsync($"{ApiRoot}/invoices/{invoice.Id}/pdf")).Content.ReadAsByteArrayAsync());

        Assert.Contains("bezahlt", paid);
        Assert.DoesNotContain("Zahlteil", paid);
    }

    [Fact]
    public async Task Pdf_OfSomeoneElsesInvoice_IsForbidden()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id));
        var (stranger, _) = await RegisterAsync("other@example.com", "Other");

        await AssertProblemAsync(await stranger.GetAsync($"{ApiRoot}/invoices/{invoice.Id}/pdf"), HttpStatusCode.Forbidden);
    }

    // ---- payment status ----

    [Fact]
    public async Task PaymentStatus_PayReopenCancel_FollowTheRules()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id));

        var paid = await ReadAsync<InvoiceDto>(await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/pay", null));
        var payTwice = await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/pay", null);
        var cancelPaid = await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/cancel", null);
        var reopened = await ReadAsync<InvoiceDto>(await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/reopen", null));
        var cancelled = await ReadAsync<InvoiceDto>(await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/cancel", null));

        Assert.Equal(PaymentStatus.Paid, paid.Status);
        Assert.NotNull(paid.PaidAt);
        await AssertProblemAsync(payTwice, HttpStatusCode.Conflict, "invoice_invalid_state");
        await AssertProblemAsync(cancelPaid, HttpStatusCode.Conflict, "invoice_invalid_state");
        Assert.Equal(PaymentStatus.Open, reopened.Status);
        Assert.Null(reopened.PaidAt);
        Assert.Equal(PaymentStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task PaymentStatus_CanBeFilteredInTheList()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id));
        await Client.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/pay", null);

        var paid = await ReadAsync<List<InvoiceDto>>(await Client.GetAsync($"{ApiRoot}/invoices?status=Paid"));
        var open = await ReadAsync<List<InvoiceDto>>(await Client.GetAsync($"{ApiRoot}/invoices?status=Open"));

        Assert.Single(paid);
        Assert.Empty(open);
    }

    [Fact]
    public async Task PaymentStatus_CannotBeChangedByTheUserTheInvoiceIsFor()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var (member, session) = await RegisterAsync();
        var invoice = await IssueAsync(await SeedUsedBookingAsync(room.Id, session.User.Id));

        await AssertProblemAsync(await member.PostAsync($"{ApiRoot}/invoices/{invoice.Id}/pay", null), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ABookingWithAnInvoice_CannotBeDeleted()
    {
        var room = await CreateRoomAsync();
        await SetRateAsync(room.Id, 30m);
        var bookingId = await SeedUsedBookingAsync(room.Id, (await CreateUserAsync()).Id);
        await IssueAsync(bookingId);

        var response = await Client.DeleteAsync($"{ApiRoot}/bookings/{bookingId}");

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "booking_invoiced");
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"{ApiRoot}/bookings/{bookingId}")).StatusCode);
    }
}

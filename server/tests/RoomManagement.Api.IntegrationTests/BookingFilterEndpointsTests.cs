using System.Net;
using System.Net.Http.Json;
using RoomManagement.Application.Bookings;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>The optional filters of the booking lists, which the terminal uses to find a user's booking.</summary>
[Collection(ApiCollection.Name)]
public class BookingFilterEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly DateTimeOffset Start = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private async Task<Guid[]> IdsAsync(string url) =>
        (await ReadAsync<List<BookingDto>>(await Client.GetAsync(url))).Select(b => b.Id).ToArray();

    private async Task CancelAsync(Guid bookingId)
    {
        var response = await Client.PostAsync($"{ApiRoot}/bookings/{bookingId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // ---- the filters of the lists ----

    [Fact]
    public async Task ListByRoom_CanBeLimitedToOneUser()
    {
        var room = await CreateRoomAsync();
        var jan = await CreateUserAsync("jan@example.com");
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        var mine = await CreateBookingAsync(room.Id, jan.Id, Start, Start.AddHours(1));
        await CreateBookingAsync(room.Id, anna.Id, Start.AddHours(1), Start.AddHours(2));

        var ids = await IdsAsync($"{ApiRoot}/rooms/{room.Id}/bookings?userId={jan.Id}");

        Assert.Equal([mine.Id], ids);
    }

    [Fact]
    public async Task ListByRoom_ForAUserWithoutBookings_IsAnEmptyArray()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));

        var response = await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings?userId={Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ListByRoom_AUserIdThatIsNotAGuid_ReturnsBadRequestProblem()
    {
        var room = await CreateRoomAsync();

        var response = await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings?userId=not-a-guid");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task ListByRoom_ActiveOnly_LeavesOutCancelledBookings_AndTheOtherFiltersStillApply()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var kept = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var cancelled = await CreateBookingAsync(room.Id, user.Id, Start.AddHours(1), Start.AddHours(2));
        await CancelAsync(cancelled.Id);
        var later = await CreateBookingAsync(room.Id, user.Id, Start.AddHours(3), Start.AddHours(4));

        var all = await IdsAsync($"{ApiRoot}/rooms/{room.Id}/bookings");
        var active = await IdsAsync($"{ApiRoot}/rooms/{room.Id}/bookings?activeOnly=true");
        var activeInWindow = await IdsAsync(
            $"{ApiRoot}/rooms/{room.Id}/bookings?activeOnly=true&userId={user.Id}&from={Iso(Start.AddHours(2))}&to={Iso(Start.AddHours(5))}");

        Assert.Equal([kept.Id, cancelled.Id, later.Id], all);
        Assert.Equal([kept.Id, later.Id], active);
        Assert.Equal([later.Id], activeInWindow);
    }

    [Fact]
    public async Task ListByUser_ActiveOnly_LeavesOutCancelledBookings()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var kept = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var cancelled = await CreateBookingAsync(room.Id, user.Id, Start.AddHours(1), Start.AddHours(2));
        await CancelAsync(cancelled.Id);

        var active = await IdsAsync($"{ApiRoot}/users/{user.Id}/bookings?activeOnly=true");

        Assert.Equal([kept.Id], active);
    }

    [Fact]
    public async Task ABooking_SaysWhenCheckInOpens_AndThatItWasNotCheckedOutYet()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();

        var booking = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var json = await (await Client.GetAsync($"{ApiRoot}/bookings/{booking.Id}")).Content.ReadAsStringAsync();

        Assert.Equal(Start.AddMinutes(-10), booking.CheckInOpensAt);
        Assert.Contains("\"checkInOpensAt\":\"2030-06-03T08:50:00+00:00\"", json);
        Assert.Contains("\"checkedOutAt\":null", json);
        Assert.Equal(BookingStatus.Booked, booking.Status);
    }
}

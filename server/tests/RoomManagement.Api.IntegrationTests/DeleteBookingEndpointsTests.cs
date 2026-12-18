using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomManagement.Application.Bookings;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Api.IntegrationTests;

/// <summary><c>DELETE /api/v1/bookings/{id}</c>: removes a booking for good.</summary>
[Collection(ApiCollection.Name)]
public class DeleteBookingEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly DateTimeOffset Start = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient client, Guid id) =>
        client.DeleteAsync($"{ApiRoot}/bookings/{id}");

    private async Task<BookingDto[]> BookingsOfRoomAsync(Guid roomId) =>
        (await ReadAsync<List<BookingDto>>(await Client.GetAsync($"{ApiRoot}/rooms/{roomId}/bookings"))).ToArray();

    // ---- deleting ----

    [Fact]
    public async Task Delete_RemovesTheBooking_AnswersWithNoContent_AndItIsGoneFromEveryList()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));

        var response = await DeleteAsync(Client, booking.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        await AssertProblemAsync(await Client.GetAsync($"{ApiRoot}/bookings/{booking.Id}"), HttpStatusCode.NotFound, "booking_not_found");
        Assert.Empty(await BookingsOfRoomAsync(room.Id));
        Assert.Empty(await ReadAsync<List<BookingDto>>(await Client.GetAsync($"{ApiRoot}/users/{user.Id}/bookings")));
    }

    [Fact]
    public async Task Delete_TheTimeIsFreeAgain()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var overlapping = new { userId = user.Id, start = Start.AddMinutes(30), end = Start.AddMinutes(90) };
        await AssertProblemAsync(
            await Client.PostAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/bookings", overlapping, Json), HttpStatusCode.Conflict, "booking_overlap");

        await DeleteAsync(Client, booking.Id);

        var again = await Client.PostAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/bookings", overlapping, Json);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task Delete_UnlikeCancel_LeavesNothingBehind()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var cancelled = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var deleted = await CreateBookingAsync(room.Id, user.Id, Start.AddHours(2), Start.AddHours(3));
        await Client.PostAsync($"{ApiRoot}/bookings/{cancelled.Id}/cancel", content: null);

        await DeleteAsync(Client, deleted.Id);

        var left = await BookingsOfRoomAsync(room.Id);
        var only = Assert.Single(left);
        Assert.Equal(cancelled.Id, only.Id);
        Assert.Equal(BookingStatus.Cancelled, only.Status);
    }

    [Fact]
    public async Task Delete_OnlyDeletesThatBooking()
    {
        var room = await CreateRoomAsync();
        var otherRoom = await CreateRoomAsync("H2.302");
        var user = await CreateUserAsync();
        var deleted = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
        var sameRoom = await CreateBookingAsync(room.Id, user.Id, Start.AddHours(1), Start.AddHours(2));
        var elsewhere = await CreateBookingAsync(otherRoom.Id, user.Id, Start, Start.AddHours(1));

        await DeleteAsync(Client, deleted.Id);

        Assert.Equal([sameRoom.Id], (await BookingsOfRoomAsync(room.Id)).Select(b => b.Id));
        Assert.Equal([elsewhere.Id], (await BookingsOfRoomAsync(otherRoom.Id)).Select(b => b.Id));
        Assert.Equal(2, (await ReadAsync<List<BookingDto>>(await Client.GetAsync($"{ApiRoot}/users/{user.Id}/bookings"))).Count);
    }

    [Fact]
    public async Task Delete_TheUserAndTheRoom_AreKept()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));

        await DeleteAsync(Client, booking.Id);

        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"{ApiRoot}/users/{user.Id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_Twice_IsNotFoundTheSecondTime()
    {
        var booking = await ABookingAsync();
        await DeleteAsync(Client, booking.Id);

        var again = await DeleteAsync(Client, booking.Id);

        await AssertProblemAsync(again, HttpStatusCode.NotFound, "booking_not_found");
    }

    [Fact]
    public async Task Delete_UnknownBooking_IsNotFound()
    {
        var response = await DeleteAsync(Client, Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "booking_not_found");
    }

    [Fact]
    public async Task Delete_AnIdThatIsNotAGuid_MatchesNoRoute()
    {
        var response = await Client.DeleteAsync($"{ApiRoot}/bookings/not-a-guid");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ADeletedBooking_CanNeitherBeCancelledNorCheckedIn()
    {
        var booking = await ABookingAsync();
        await DeleteAsync(Client, booking.Id);

        await AssertProblemAsync(await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/cancel", null), HttpStatusCode.NotFound, "booking_not_found");
        await AssertProblemAsync(await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/check-in", null), HttpStatusCode.NotFound, "booking_not_found");
    }

    [Fact]
    public async Task Delete_ACancelledBooking_Works()
    {
        var booking = await ABookingAsync();
        await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/cancel", content: null);

        var response = await DeleteAsync(Client, booking.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"{ApiRoot}/bookings/{booking.Id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_ABookingThatWasCheckedIn_Works_AndTheRoomIsFreeAgain()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var now = DateTimeOffset.UtcNow;
        var booking = await CreateBookingAsync(room.Id, user.Id, now.AddMinutes(-5), now.AddHours(1));
        Assert.Equal(HttpStatusCode.NoContent, (await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/check-in", null)).StatusCode);
        var checkedIn = await ReadAsync<BookingDto>(await Client.GetAsync($"{ApiRoot}/bookings/{booking.Id}"));
        Assert.Equal(BookingStatus.CheckedIn, checkedIn.Status);

        var response = await DeleteAsync(Client, booking.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var availability = await ReadAsync<RoomAvailabilityDto>(await Client.GetAsync(
            $"{ApiRoot}/rooms/{room.Id}/availability?from={Iso(now)}&to={Iso(now.AddMinutes(30))}"));
        Assert.True(availability.IsAvailable);
    }

    // ---- who may delete ----

    [Fact]
    public async Task TheBookingOfAUserWithAPassword_CanOnlyBeDeletedByThemselves()
    {
        var room = await CreateRoomAsync();
        var (owner, ownerSession) = await RegisterAsync("jan@example.com");
        var (stranger, _) = await RegisterAsync("anna@example.com", "Anna");
        var booking = await CreateBookingAsync(room.Id, ownerSession.User.Id, Start, Start.AddHours(1));

        var anonymous = await DeleteAsync(NewClient(), booking.Id);
        var asAStranger = await DeleteAsync(stranger, booking.Id);

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(asAStranger, HttpStatusCode.Forbidden, "forbidden");
        Assert.Single(await BookingsOfRoomAsync(room.Id)); // nothing was deleted
        var asTheOwner = await DeleteAsync(owner, booking.Id);
        Assert.Equal(HttpStatusCode.NoContent, asTheOwner.StatusCode);
        Assert.Empty(await BookingsOfRoomAsync(room.Id));
    }

    [Fact]
    public async Task TheBookingOfAUserWithAPassword_CannotBeDeletedAfterLoggingOut()
    {
        var room = await CreateRoomAsync();
        var (owner, session) = await RegisterAsync();
        var booking = await CreateBookingAsync(room.Id, session.User.Id, Start, Start.AddHours(1));
        await owner.PostAsync($"{ApiRoot}/auth/logout", content: null);

        var response = await DeleteAsync(owner, booking.Id);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "login_required");
        Assert.Single(await BookingsOfRoomAsync(room.Id));
    }

    [Fact]
    public async Task AnAdminCanDeleteTheBookingOfARegisteredUser()
    {
        var room = await CreateRoomAsync();
        var (_, ownerSession) = await RegisterAsync();
        var booking = await CreateBookingAsync(room.Id, ownerSession.User.Id, Start, Start.AddHours(1));

        var response = await DeleteAsync(Client, booking.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await BookingsOfRoomAsync(room.Id));
    }

    [Fact]
    public async Task TheBookingOfAUserWithoutAPassword_NeedsAnAdmin()
    {
        var room = await CreateRoomAsync();
        var legacy = await CreateUserAsync("legacy@example.com", "Legacy");
        var (stranger, _) = await RegisterAsync();
        var booking = await CreateBookingAsync(room.Id, legacy.Id, Start, Start.AddHours(1));

        await AssertProblemAsync(await DeleteAsync(NewClient(), booking.Id), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await DeleteAsync(stranger, booking.Id), HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(Client, booking.Id)).StatusCode);
    }

    [Fact]
    public async Task AFacilityManagerCancelsInsteadOfDeleting()
    {
        var room = await CreateRoomAsync();
        var (_, ownerSession) = await RegisterAsync();
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");
        var booking = await CreateBookingAsync(room.Id, ownerSession.User.Id, Start, Start.AddHours(1));

        var deleted = await DeleteAsync(manager, booking.Id);
        var cancelled = await manager.PostAsync($"{ApiRoot}/bookings/{booking.Id}/cancel", content: null);

        await AssertProblemAsync(deleted, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
    }

    [Fact]
    public async Task Delete_AnUnknownBooking_IsNotFound_ForEveryoneAlike()
    {
        var (browser, _) = await RegisterAsync();

        await AssertProblemAsync(await DeleteAsync(NewClient(), Guid.NewGuid()), HttpStatusCode.NotFound, "booking_not_found");
        await AssertProblemAsync(await DeleteAsync(browser, Guid.NewGuid()), HttpStatusCode.NotFound, "booking_not_found");
    }

    // ---- the documentation ----

    [Fact]
    public async Task TheDocumentation_ListsTheDeletionAndWhatItCanAnswer()
    {
        var document = JsonDocument.Parse(await Client.GetStringAsync("/openapi/v1.json"));

        var operation = document.RootElement.GetProperty("paths").GetProperty("/api/v1/bookings/{id}").GetProperty("delete");

        Assert.Equal("DeleteBooking", operation.GetProperty("operationId").GetString());
        var statuses = operation.GetProperty("responses").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("204", statuses);
        Assert.Contains("401", statuses);
        Assert.Contains("403", statuses);
        Assert.Contains("404", statuses);
    }

    private async Task<BookingDto> ABookingAsync()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        return await CreateBookingAsync(room.Id, user.Id, Start, Start.AddHours(1));
    }
}

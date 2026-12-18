using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>
/// The free 30-minute slots of a room from now until the end of the day. The host runs on a clock that the test sets:
/// 12:00 UTC on 3 June 2030 is 14:00 in Zurich (summer time), so the day ends at 22:00 UTC and 20 slots are left.
/// </summary>
[Collection(ApiCollection.Name)]
public class FreeSlotsEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly DateTimeOffset Noon = new(2030, 6, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EndOfDay = new(2030, 6, 3, 22, 0, 0, TimeSpan.Zero);

    private readonly ManualClock _clock = new(Noon);
    private HttpClient? _timed;

    private HttpClient Timed => _timed ??= Factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(_clock);
        }))
        .CreateClient();

    private Task<HttpResponseMessage> GetAsync(Guid roomId) => Timed.GetAsync($"{ApiRoot}/rooms/{roomId}/free-slots");

    private async Task<FreeSlotDto[]> SlotsAsync(Guid roomId)
    {
        var response = await GetAsync(roomId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadAsync<RoomFreeSlotsDto>(response)).Slots.ToArray();
    }

    private async Task CancelAsync(Guid bookingId)
    {
        var response = await Client.PostAsync($"{ApiRoot}/bookings/{bookingId}/cancel", content: null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task AnEmptyRoom_IsFreeInEverySlotUntilTheEndOfTheDay()
    {
        var room = await CreateRoomAsync();

        var response = await GetAsync(room.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"from\":\"2030-06-03T12:00:00+00:00\"", json);
        Assert.Contains("\"to\":\"2030-06-03T22:00:00+00:00\"", json);
        Assert.Contains("{\"start\":\"2030-06-03T12:00:00+00:00\",\"end\":\"2030-06-03T12:30:00+00:00\"}", json);
        var slots = (await ReadAsync<RoomFreeSlotsDto>(response)).Slots;
        Assert.Equal(20, slots.Count);
        Assert.Equal(EndOfDay, slots[^1].End);
        Assert.All(slots, slot => Assert.Equal(TimeSpan.FromMinutes(30), slot.End - slot.Start));
    }

    [Fact]
    public async Task TheSlotThatContainsTheCurrentTime_IsTheFirstOne_AndTimeMovesOnWithTheClock()
    {
        var room = await CreateRoomAsync();
        _clock.UtcNow = Noon.AddMinutes(10);
        var at1210 = await SlotsAsync(room.Id);
        _clock.UtcNow = Noon.AddMinutes(30);
        var at1230 = await SlotsAsync(room.Id);

        Assert.Equal(Noon, at1210[0].Start);
        Assert.Equal(Noon.AddMinutes(30), at1230[0].Start);
        Assert.Equal(at1210.Length - 1, at1230.Length);
    }

    [Fact]
    public async Task ABooking_BlocksTheSlotsItOverlaps()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddHours(1), Noon.AddHours(1).AddMinutes(45));

        var starts = (await SlotsAsync(room.Id)).Select(s => s.Start).ToArray();

        Assert.DoesNotContain(Noon.AddHours(1), starts);
        Assert.DoesNotContain(Noon.AddHours(1).AddMinutes(30), starts);
        Assert.Contains(Noon.AddMinutes(30), starts);
        Assert.Contains(Noon.AddHours(2), starts);
        Assert.Equal(20 - 2, starts.Length);
    }

    [Fact]
    public async Task ACancelledBooking_DoesNotBlock()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddHours(1), Noon.AddHours(2));
        await CancelAsync(booking.Id);

        var slots = await SlotsAsync(room.Id);

        Assert.Equal(20, slots.Length);
    }

    [Fact]
    public async Task ARoomBookedOutForTheRestOfTheDay_HasNoSlots()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddHours(-1), EndOfDay.AddHours(2));

        var response = await GetAsync(room.Id);

        Assert.Contains("\"slots\":[]", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ABookingOfTomorrow_DoesNotMatter()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        await CreateBookingAsync(room.Id, user.Id, EndOfDay.AddHours(3), EndOfDay.AddHours(4));

        var slots = await SlotsAsync(room.Id);

        Assert.Equal(20, slots.Length);
    }

    [Fact]
    public async Task AnInactiveRoom_HasNoSlots()
    {
        var room = await CreateRoomAsync();
        await DeactivateAsync("rooms", room.Id);

        var slots = await SlotsAsync(room.Id);

        Assert.Empty(slots);
    }

    [Fact]
    public async Task UnknownRoom_ReturnsNotFoundProblem()
    {
        var response = await GetAsync(Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "room_not_found");
    }

    [Fact]
    public async Task NoParametersAreNeeded_AndOnesThatWereOnceAcceptedAreIgnored()
    {
        var room = await CreateRoomAsync();

        var response = await Timed.GetAsync(
            $"{ApiRoot}/rooms/{room.Id}/free-slots?from=2030-01-01T00:00:00Z&to=2030-01-02T00:00:00Z&minMinutes=5");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(20, (await ReadAsync<RoomFreeSlotsDto>(response)).Slots.Count);
    }
}

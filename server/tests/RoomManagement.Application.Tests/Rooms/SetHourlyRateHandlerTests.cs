using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Tests.Fakes;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Tests.Rooms;

public class SetHourlyRateHandlerTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly FakeRoomRepository _rooms = new();
    private readonly FakeUnitOfWork _unitOfWork = new();

    private SetHourlyRateHandler Handler() => new(_rooms, _unitOfWork, new SetHourlyRateRequestValidator());

    private Room SeedRoom()
    {
        var room = Room.Create("H2.301", "Campus", 3, 24);
        _rooms.Add(room);
        return room;
    }

    [Fact]
    public async Task SetRate_ChangesTheRoom_AndSaves()
    {
        var room = SeedRoom();

        var result = await Handler().HandleAsync(room.Id, new SetHourlyRateRequest(35.5m), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(35.5m, result.Value.HourlyRate);
        Assert.Equal(35.5m, room.HourlyRate);
        Assert.Equal(1, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task SetRate_Zero_MakesTheRoomFree()
    {
        var room = SeedRoom();
        room.SetHourlyRate(20m);

        var result = await Handler().HandleAsync(room.Id, new SetHourlyRateRequest(0m), Ct);

        Assert.Equal(0m, result.Value.HourlyRate);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public async Task SetRate_OutOfRange_IsAValidationError_AndChangesNothing(int rate)
    {
        var room = SeedRoom();

        var result = await Handler().HandleAsync(room.Id, new SetHourlyRateRequest(rate), Ct);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        Assert.Equal(0m, room.HourlyRate);
        Assert.Equal(0, _unitOfWork.SaveCount);
    }

    [Fact]
    public async Task SetRate_UnknownRoom_IsNotFound()
    {
        var result = await Handler().HandleAsync(Guid.NewGuid(), new SetHourlyRateRequest(10m), Ct);

        Assert.Equal("room_not_found", result.Error!.Code);
    }

    [Fact]
    public void RoomDto_ShowsTheRate()
    {
        var room = SeedRoom();
        room.SetHourlyRate(12m);

        Assert.Equal(12m, RoomDto.From(room).HourlyRate);
    }
}

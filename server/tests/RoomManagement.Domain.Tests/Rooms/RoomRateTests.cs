using RoomManagement.Domain.Common;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Domain.Tests.Rooms;

public class RoomRateTests
{
    private static Room NewRoom() => Room.Create("H2.301", "Campus", 3, 24);

    [Fact]
    public void ANewRoom_IsFreeOfCharge() => Assert.Equal(0m, NewRoom().HourlyRate);

    [Fact]
    public void SetHourlyRate_SetsTheRate()
    {
        var room = NewRoom();

        room.SetHourlyRate(35m);

        Assert.Equal(35m, room.HourlyRate);
    }

    [Fact]
    public void SetHourlyRate_RoundsToWholeRappen()
    {
        var room = NewRoom();

        room.SetHourlyRate(12.345m);

        Assert.Equal(12.35m, room.HourlyRate);
    }

    [Fact]
    public void SetHourlyRate_Zero_MakesTheRoomFreeAgain()
    {
        var room = NewRoom();
        room.SetHourlyRate(35m);

        room.SetHourlyRate(0m);

        Assert.Equal(0m, room.HourlyRate);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(10_000.01)]
    public void SetHourlyRate_OutOfRange_Throws(double rate) =>
        Assert.Throws<DomainException>(() => NewRoom().SetHourlyRate((decimal)rate));

    [Fact]
    public void Update_KeepsTheRate()
    {
        var room = NewRoom();
        room.SetHourlyRate(35m);

        room.Update("H2.302", "Campus", 3, 30);

        Assert.Equal(35m, room.HourlyRate);
    }
}

using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Rooms;

public sealed record CreateRoomRequest(string Name, string Building, int Floor, int Capacity);

public sealed record UpdateRoomRequest(string Name, string Building, int Floor, int Capacity);

public sealed record AssignReaderRequest(string ReaderId);

/// <param name="HourlyRate">The price of one hour in CHF; 0 makes the room free of charge.</param>
public sealed record SetHourlyRateRequest(decimal HourlyRate);

public sealed record ListRoomsQuery(string? Building = null, bool ActiveOnly = false);

public sealed record RoomDto(
    Guid Id, string Name, string Building, int Floor, int Capacity, string? ReaderId, bool IsActive,
    decimal HourlyRate = 0m)
{
    public static RoomDto From(Room room) =>
        new(room.Id, room.Name, room.Building, room.Floor, room.Capacity, room.ReaderId?.Value, room.IsActive, room.HourlyRate);
}

using RoomManagement.Application.Common;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>A clock that the test sets, for the tests whose outcome depends on the time.</summary>
public sealed class ManualClock(DateTimeOffset utcNow) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
}

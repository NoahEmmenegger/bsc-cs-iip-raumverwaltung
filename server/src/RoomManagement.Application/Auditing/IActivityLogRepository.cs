using RoomManagement.Domain.Auditing;

namespace RoomManagement.Application.Auditing;

public interface IActivityLogRepository
{
    /// <summary>The newest entries first. Null filters match everything.</summary>
    Task<IReadOnlyList<ActivityLogEntry>> ListAsync(
        string? entityType, string? entityId, Guid? actorUserId, DateTimeOffset? from, DateTimeOffset? to, int limit,
        CancellationToken cancellationToken);
}

using RoomManagement.Application.Auditing;
using RoomManagement.Domain.Auditing;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeActivityLogRepository : IActivityLogRepository
{
    public List<ActivityLogEntry> Items { get; } = [];

    public Task<IReadOnlyList<ActivityLogEntry>> ListAsync(
        string? entityType, string? entityId, Guid? actorUserId, DateTimeOffset? from, DateTimeOffset? to, int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ActivityLogEntry>>(Items
            .Where(e => (entityType is null || string.Equals(e.EntityType, entityType, StringComparison.OrdinalIgnoreCase))
                        && (entityId is null || e.EntityId == entityId)
                        && (actorUserId is null || e.ActorUserId == actorUserId)
                        && (from is null || e.OccurredAt >= from)
                        && (to is null || e.OccurredAt < to))
            .OrderByDescending(e => e.OccurredAt)
            .Take(limit)
            .ToList());
}

using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Auditing;
using RoomManagement.Domain.Auditing;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class ActivityLogRepository(AppDbContext db) : IActivityLogRepository
{
    public async Task<IReadOnlyList<ActivityLogEntry>> ListAsync(
        string? entityType, string? entityId, Guid? actorUserId, DateTimeOffset? from, DateTimeOffset? to, int limit,
        CancellationToken cancellationToken)
    {
        IQueryable<ActivityLogEntry> query = db.ActivityLog.AsNoTracking();
        if (entityType is not null)
        {
            var lower = entityType.ToLowerInvariant();
            query = query.Where(e => e.EntityType.ToLower() == lower);
        }

        if (entityId is not null)
            query = query.Where(e => e.EntityId == entityId);
        if (actorUserId is { } actor)
            query = query.Where(e => e.ActorUserId == actor);
        if (from is { } start)
            query = query.Where(e => e.OccurredAt >= start.ToUniversalTime());
        if (to is { } end)
            query = query.Where(e => e.OccurredAt < end.ToUniversalTime());

        return await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(limit)
            .ToListAsync(cancellationToken);
    }
}

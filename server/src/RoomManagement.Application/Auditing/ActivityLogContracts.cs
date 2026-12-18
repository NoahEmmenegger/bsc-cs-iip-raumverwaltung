using RoomManagement.Domain.Auditing;

namespace RoomManagement.Application.Auditing;

/// <param name="EntityType">Only entries about this kind of thing, such as <c>Booking</c>; compared ignoring case.</param>
/// <param name="EntityId">Only entries about this one thing.</param>
/// <param name="ActorUserId">Only what this authenticated user did.</param>
/// <param name="Limit">At most this many entries, the newest first. <see cref="ListActivityLogQuery.DefaultLimit"/> if null.</param>
public sealed record ListActivityLogQuery(
    string? EntityType = null, string? EntityId = null, Guid? ActorUserId = null, DateTimeOffset? From = null,
    DateTimeOffset? To = null, int? Limit = null)
{
    public const int DefaultLimit = 100;
    public const int MaxLimit = 1000;
}

public sealed record ActivityLogEntryDto(
    Guid Id, DateTimeOffset OccurredAt, Guid? ActorUserId, string Action, string EntityType, string EntityId,
    string? Details)
{
    public static ActivityLogEntryDto From(ActivityLogEntry entry) => new(
        entry.Id, entry.OccurredAt, entry.ActorUserId, entry.Action, entry.EntityType, entry.EntityId, entry.Details);
}

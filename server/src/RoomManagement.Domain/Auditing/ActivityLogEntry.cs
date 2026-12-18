using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Auditing;

/// <summary>
/// One line of the activity log: something relevant happened to a booking, an invoice, a room, a user or a reader key.
/// Entries are only ever added; nothing changes or removes them.
/// </summary>
public class ActivityLogEntry
{
    public const int MaxActionLength = 50;
    public const int MaxEntityTypeLength = 30;
    public const int MaxDetailsLength = 500;

    public Guid Id { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The logged-in user who did it; null if nobody was logged in, as at a room's terminal.</summary>
    public Guid? ActorUserId { get; private set; }

    /// <summary>What happened, such as <c>booking.checked_in</c>.</summary>
    public string Action { get; private set; }

    /// <summary>What kind of thing it happened to, such as <c>Booking</c>.</summary>
    public string EntityType { get; private set; }

    public string EntityId { get; private set; }

    /// <summary>More about it in plain text, for example whose booking it was; may be empty.</summary>
    public string? Details { get; private set; }

    private ActivityLogEntry(
        Guid id, DateTimeOffset occurredAt, Guid? actorUserId, string action, string entityType, string entityId,
        string? details)
    {
        Id = id;
        OccurredAt = occurredAt;
        ActorUserId = actorUserId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
    }

    public static ActivityLogEntry Create(
        DateTimeOffset occurredAt, Guid? actorUserId, string action, string entityType, string entityId,
        string? details = null)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Length > MaxActionLength)
            throw new DomainException($"Action must be 1 to {MaxActionLength} characters.");
        if (string.IsNullOrWhiteSpace(entityType) || entityType.Length > MaxEntityTypeLength)
            throw new DomainException($"Entity type must be 1 to {MaxEntityTypeLength} characters.");
        if (string.IsNullOrWhiteSpace(entityId))
            throw new DomainException("Entity id is required.");

        var trimmedDetails = details?.Trim();
        if (trimmedDetails is { Length: > MaxDetailsLength })
            trimmedDetails = trimmedDetails[..MaxDetailsLength];

        return new ActivityLogEntry(
            Guid.NewGuid(), occurredAt.ToUniversalTime(), actorUserId, action, entityType, entityId,
            string.IsNullOrEmpty(trimmedDetails) ? null : trimmedDetails);
    }
}

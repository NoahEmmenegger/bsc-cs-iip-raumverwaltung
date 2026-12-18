using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;

namespace RoomManagement.Application.Auditing;

/// <summary>
/// Reads the activity log. The log is written by the persistence layer whenever bookings, invoices, rooms or users
/// change (see the unit of work), so nothing that changes them can skip it. Only an admin may read it.
/// </summary>
public sealed class ListActivityLogHandler(IActivityLogRepository log, IValidator<ListActivityLogQuery> validator)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<IReadOnlyList<ActivityLogEntryDto>>> HandleAsync(
        ListActivityLogQuery query, Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor) is { } denied)
            return denied;
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        var entries = await log.ListAsync(
            string.IsNullOrWhiteSpace(query.EntityType) ? null : query.EntityType.Trim(),
            string.IsNullOrWhiteSpace(query.EntityId) ? null : query.EntityId.Trim(),
            query.ActorUserId, query.From, query.To, query.Limit ?? ListActivityLogQuery.DefaultLimit, cancellationToken);

        return Result<IReadOnlyList<ActivityLogEntryDto>>.Success(entries.Select(ActivityLogEntryDto.From).ToList());
    }
}

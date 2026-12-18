namespace RoomManagement.Application.Common;

public interface IUnitOfWork
{
    /// <exception cref="DataConflictException">A uniqueness or overlap rule enforced by the database was violated.</exception>
    /// <param name="verifiedActorUserId">The user verified by a terminal ticket, if applicable.</param>
    Task SaveChangesAsync(CancellationToken cancellationToken, Guid? verifiedActorUserId = null);
}

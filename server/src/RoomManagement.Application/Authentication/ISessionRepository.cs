using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

/// <summary>A session that is still valid, with the user it belongs to.</summary>
public sealed record ActiveSession(Session Session, User User);

public interface ISessionRepository
{
    /// <summary>
    /// The session with this token hash, if it has not expired at <paramref name="now"/> and its user is active; null
    /// otherwise. Not tracked: this is asked on every request that carries a session cookie.
    /// </summary>
    Task<ActiveSession?> FindActiveAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The session with this token hash whether it has expired or not, tracked so that it can be removed.</summary>
    Task<Session?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken);

    void Add(Session session);

    void Remove(Session session);

    /// <summary>Ends every session of the user (at once, not with the next save).</summary>
    Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes every session that has expired at <paramref name="now"/> (at once, not with the next save).</summary>
    Task DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

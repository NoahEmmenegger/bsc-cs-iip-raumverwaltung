using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class SessionRepository(AppDbContext db) : ISessionRepository
{
    public async Task<ActiveSession?> FindActiveAsync(
        string tokenHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Npgsql only accepts UTC values (offset 0) as timestamptz parameters.
        var utcNow = now.ToUniversalTime();

        var found = await db.Sessions
            .AsNoTracking()
            .Where(s => s.TokenHash == tokenHash && s.ExpiresAt > utcNow)
            .Join(db.Users.Where(u => u.IsActive), s => s.UserId, u => u.Id, (session, user) => new { session, user })
            .FirstOrDefaultAsync(cancellationToken);

        return found is null ? null : new ActiveSession(found.session, found.user);
    }

    public Task<Session?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        db.Sessions.FirstOrDefaultAsync(s => s.TokenHash == tokenHash, cancellationToken);

    public void Add(Session session) => db.Sessions.Add(session);

    public void Remove(Session session) => db.Sessions.Remove(session);

    public async Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    public async Task DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var utcNow = now.ToUniversalTime();

        await db.Sessions.Where(s => s.ExpiresAt <= utcNow).ExecuteDeleteAsync(cancellationToken);
    }
}

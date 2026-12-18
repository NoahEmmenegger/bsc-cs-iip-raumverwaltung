using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeSessionRepository(FakeUserRepository users) : ISessionRepository
{
    public List<Session> Items { get; } = [];

    /// <summary>How often expired sessions were cleaned up.</summary>
    public int DeleteExpiredCalls { get; private set; }

    public Task<ActiveSession?> FindActiveAsync(string tokenHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var session = Items.FirstOrDefault(s => s.TokenHash == tokenHash && !s.IsExpired(now));
        var user = session is null ? null : users.Items.FirstOrDefault(u => u.Id == session.UserId && u.IsActive);

        return Task.FromResult(session is null || user is null ? null : new ActiveSession(session, user));
    }

    public Task<Session?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(s => s.TokenHash == tokenHash));

    public void Add(Session session) => Items.Add(session);

    public void Remove(Session session) => Items.Remove(session);

    public Task DeleteForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        Items.RemoveAll(s => s.UserId == userId);
        return Task.CompletedTask;
    }

    public Task DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        DeleteExpiredCalls++;
        Items.RemoveAll(s => s.IsExpired(now));
        return Task.CompletedTask;
    }
}

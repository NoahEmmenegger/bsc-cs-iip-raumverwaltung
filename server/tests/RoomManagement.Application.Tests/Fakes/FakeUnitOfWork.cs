using RoomManagement.Application.Common;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveCount { get; private set; }

    /// <summary>Makes every save fail with this exception, like a database that refuses the change.</summary>
    public Exception? FailWith { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken, Guid? verifiedActorUserId = null)
    {
        SaveCount++;
        return FailWith is { } exception ? Task.FromException(exception) : Task.CompletedTask;
    }
}

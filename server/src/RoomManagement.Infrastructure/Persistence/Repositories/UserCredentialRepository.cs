using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class UserCredentialRepository(AppDbContext db) : IUserCredentialRepository
{
    // Tracked on purpose: checking a password records the attempt on it, and the handler saves that.
    public Task<UserCredential?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserCredentials.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);

    public void Add(UserCredential credential) => db.UserCredentials.Add(credential);
}

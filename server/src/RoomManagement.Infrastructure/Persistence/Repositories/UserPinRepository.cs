using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class UserPinRepository(AppDbContext db) : IUserPinRepository
{
    // Tracked on purpose: checking a PIN records the attempt on it, and the handler saves that.
    public Task<UserPin?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserPins.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    public void Add(UserPin pin) => db.UserPins.Add(pin);

    public void Remove(UserPin pin) => db.UserPins.Remove(pin);
}

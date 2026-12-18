using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class OneTimeCodeRepository(AppDbContext db) : IOneTimeCodeRepository
{
    public Task<OneTimeCode?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        db.OneTimeCodes.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);

    public void Add(OneTimeCode code) => db.OneTimeCodes.Add(code);
}

using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeOneTimeCodeRepository : IOneTimeCodeRepository
{
    public List<OneTimeCode> Items { get; } = [];

    public Task<OneTimeCode?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(c => c.UserId == userId));

    public void Add(OneTimeCode code) => Items.Add(code);
}

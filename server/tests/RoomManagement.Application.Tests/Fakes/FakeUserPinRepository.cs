using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeUserPinRepository : IUserPinRepository
{
    public List<UserPin> Items { get; } = [];

    public Task<UserPin?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(p => p.UserId == userId));

    public void Add(UserPin pin) => Items.Add(pin);

    public void Remove(UserPin pin) => Items.Remove(pin);
}

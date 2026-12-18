using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeUserCredentialRepository : IUserCredentialRepository
{
    public List<UserCredential> Items { get; } = [];

    public Task<UserCredential?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(c => c.UserId == userId));

    public void Add(UserCredential credential) => Items.Add(credential);
}

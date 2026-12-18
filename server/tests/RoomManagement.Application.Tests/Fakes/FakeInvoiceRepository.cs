using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeInvoiceRepository : IInvoiceRepository
{
    public List<Invoice> Items { get; } = [];

    public Task<Invoice?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(i => i.Id == id));

    public Task<Invoice?> GetByBookingIdAsync(Guid bookingId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(i => i.BookingId == bookingId));

    public Task<IReadOnlySet<Guid>> GetInvoicedBookingIdsAsync(
        IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<Guid>>(Items.Select(i => i.BookingId).Where(bookingIds.Contains).ToHashSet());

    public Task<IReadOnlyList<Invoice>> ListAsync(Guid? userId, PaymentStatus? status, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invoice>>(Items
            .Where(i => (userId is null || i.UserId == userId) && (status is null || i.Status == status))
            .OrderByDescending(i => i.IssuedAt)
            .ToList());

    private long _sequence;

    public Task<long> NextSequenceAsync(CancellationToken cancellationToken) => Task.FromResult(++_sequence);

    public void Add(Invoice invoice) => Items.Add(invoice);
}

using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class InvoiceRepository(AppDbContext db) : IInvoiceRepository
{
    public Task<Invoice?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        db.Invoices.FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

    public Task<Invoice?> GetByBookingIdAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Invoices.FirstOrDefaultAsync(i => i.BookingId == bookingId, cancellationToken);

    public async Task<IReadOnlySet<Guid>> GetInvoicedBookingIdsAsync(
        IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken)
    {
        if (bookingIds.Count == 0)
            return new HashSet<Guid>();

        var ids = bookingIds.ToArray();
        var invoiced = await db.Invoices
            .AsNoTracking()
            .Where(i => ids.Contains(i.BookingId))
            .Select(i => i.BookingId)
            .ToListAsync(cancellationToken);

        return invoiced.ToHashSet();
    }

    public async Task<IReadOnlyList<Invoice>> ListAsync(
        Guid? userId, PaymentStatus? status, CancellationToken cancellationToken)
    {
        IQueryable<Invoice> query = db.Invoices.AsNoTracking();
        if (userId is { } wantedUser)
            query = query.Where(i => i.UserId == wantedUser);
        if (status is { } wantedStatus)
            query = query.Where(i => i.Status == wantedStatus);

        return await query.OrderByDescending(i => i.IssuedAt).ThenBy(i => i.Number).ToListAsync(cancellationToken);
    }

    public Task<long> NextSequenceAsync(CancellationToken cancellationToken) =>
        db.Database.SqlQueryRaw<long>($"SELECT nextval('{AppDbContext.InvoiceSequence}') AS \"Value\"")
            .SingleAsync(cancellationToken);

    public void Add(Invoice invoice) => db.Invoices.Add(invoice);
}

using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Billing;

public interface IInvoiceRepository
{
    Task<Invoice?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <returns>The invoice of the booking, or null if it has none (one booking has at most one).</returns>
    Task<Invoice?> GetByBookingIdAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>The ids of the bookings in <paramref name="bookingIds"/> that already have an invoice.</summary>
    Task<IReadOnlySet<Guid>> GetInvoicedBookingIdsAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken);

    /// <returns>The matching invoices, the newest first. Null filters match everything.</returns>
    Task<IReadOnlyList<Invoice>> ListAsync(Guid? userId, PaymentStatus? status, CancellationToken cancellationToken);

    /// <summary>The next invoice number. Numbers are never handed out twice, but one that is not used leaves a gap.</summary>
    Task<long> NextSequenceAsync(CancellationToken cancellationToken);

    void Add(Invoice invoice);
}

using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Application.Billing;

/// <summary>What using the room costs for a booking.</summary>
/// <param name="IsFinal">
/// True once the usage is over and the amount can no longer change; before that it is what the booking would cost if it
/// ran as planned (an early check-out will lower it).
/// </param>
public sealed record BookingCostDto(
    Guid BookingId, decimal HourlyRate, int BilledMinutes, decimal Amount, string Currency, bool IsFinal, Guid? InvoiceId);

public sealed record ListInvoicesQuery(Guid? UserId = null, PaymentStatus? Status = null);

public sealed record InvoiceDto(
    Guid Id,
    string Number,
    Guid BookingId,
    Guid UserId,
    Guid RoomId,
    DateTimeOffset PeriodStart,
    DateTimeOffset PeriodEnd,
    int BilledMinutes,
    decimal HourlyRate,
    decimal Amount,
    decimal VatRate,
    decimal VatAmount,
    string Currency,
    DateTimeOffset IssuedAt,
    DateTimeOffset DueAt,
    PaymentStatus Status,
    DateTimeOffset? PaidAt)
{
    public static InvoiceDto From(Invoice invoice) => new(
        invoice.Id, invoice.Number, invoice.BookingId, invoice.UserId, invoice.RoomId, invoice.PeriodStart,
        invoice.PeriodEnd, invoice.BilledMinutes, invoice.HourlyRate, invoice.Amount, invoice.VatRate, invoice.VatAmount,
        invoice.Currency, invoice.IssuedAt, invoice.DueAt, invoice.Status, invoice.PaidAt);
}

/// <summary>The invoices that were issued by one run.</summary>
public sealed record IssueDueInvoicesResultDto(IReadOnlyList<InvoiceDto> Issued);

public sealed record InvoicePdfDto(string FileName, byte[] Content);

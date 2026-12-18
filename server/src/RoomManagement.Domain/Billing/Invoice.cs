using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Billing;

public enum PaymentStatus
{
    /// <summary>Issued and not paid yet.</summary>
    Open,

    Paid,

    /// <summary>Withdrawn; it is kept as a record but nothing is owed.</summary>
    Cancelled,
}

/// <summary>
/// The invoice for the use of a room: one per booking. It keeps the period, the rate and the amount as they were when it
/// was issued, so that a later change of the room's rate does not change an invoice that exists.
/// </summary>
public class Invoice
{
    public Guid Id { get; private set; }

    /// <summary>The number of the invoice in the order in which they were issued; it never repeats.</summary>
    public long Sequence { get; private set; }

    /// <summary>The number that is printed on the invoice: the year and the <see cref="Sequence"/>, such as <c>2026-00012</c>.</summary>
    public string Number { get; private set; }

    public Guid BookingId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid RoomId { get; private set; }

    /// <summary>The period that was used: the booking's start and its end at the time of issue.</summary>
    public DateTimeOffset PeriodStart { get; private set; }

    public DateTimeOffset PeriodEnd { get; private set; }

    public int BilledMinutes { get; private set; }

    /// <summary>The rate per hour that was charged, in CHF.</summary>
    public decimal HourlyRate { get; private set; }

    /// <summary>What has to be paid, including value added tax.</summary>
    public decimal Amount { get; private set; }

    /// <summary>The rate of value added tax in percent that the amount includes; 0 if no tax is charged.</summary>
    public decimal VatRate { get; private set; }

    /// <summary>The value added tax that is contained in <see cref="Amount"/>, rounded to whole rappen.</summary>
    public decimal VatAmount => VatRate <= 0
        ? 0m
        : decimal.Round(Amount * VatRate / (100m + VatRate), 2, MidpointRounding.AwayFromZero);

    /// <summary><see cref="Amount"/> without value added tax.</summary>
    public decimal NetAmount => Amount - VatAmount;

    public string Currency { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>The day until which the invoice has to be paid.</summary>
    public DateTimeOffset DueAt { get; private set; }

    public PaymentStatus Status { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    private Invoice(
        Guid id, long sequence, string number, Guid bookingId, Guid userId, Guid roomId, DateTimeOffset periodStart,
        DateTimeOffset periodEnd, int billedMinutes, decimal hourlyRate, decimal amount, decimal vatRate,
        DateTimeOffset issuedAt, DateTimeOffset dueAt)
    {
        Id = id;
        Sequence = sequence;
        Number = number;
        BookingId = bookingId;
        UserId = userId;
        RoomId = roomId;
        PeriodStart = periodStart;
        PeriodEnd = periodEnd;
        BilledMinutes = billedMinutes;
        HourlyRate = hourlyRate;
        Amount = amount;
        VatRate = vatRate;
        Currency = UsageCost.Currency;
        IssuedAt = issuedAt;
        DueAt = dueAt;
        Status = PaymentStatus.Open;
    }

    /// <summary>Invoices a booking whose usage is over (see <see cref="Booking.IsBillable"/>).</summary>
    /// <param name="hourlyRate">The room's rate, including value added tax; it must be above zero.</param>
    /// <param name="sequence">The next free invoice number; invoices are numbered one after the other.</param>
    /// <param name="vatRate">The rate of value added tax in percent that the rate includes; 0 for none.</param>
    /// <param name="paymentTermDays">The days after the invoice date until it is due.</param>
    public static Invoice Issue(
        Booking booking, decimal hourlyRate, DateTimeOffset now, long sequence, decimal vatRate = 0m,
        int paymentTermDays = 30)
    {
        ArgumentNullException.ThrowIfNull(booking);

        if (hourlyRate <= 0)
            throw new DomainException("A room without an hourly rate cannot be invoiced.");
        if (sequence <= 0)
            throw new DomainException("The invoice number must be positive.");
        if (vatRate is < 0 or > 100)
            throw new DomainException("The VAT rate must be between 0 and 100 percent.");
        if (paymentTermDays < 0)
            throw new DomainException("The payment term must not be negative.");
        if (!booking.IsBillable(now))
            throw new InvalidStateTransitionException(
                $"A {booking.Status} booking cannot be invoiced: the room must have been used, and the use must be over.");

        var id = Guid.NewGuid();
        var issuedAt = now.ToUniversalTime();
        var number = $"{issuedAt:yyyy}-{sequence:D5}";

        return new Invoice(
            id, sequence, number, booking.Id, booking.UserId, booking.RoomId, booking.Start, booking.End,
            UsageCost.BilledMinutes(booking.Duration), hourlyRate, UsageCost.Calculate(hourlyRate, booking.Duration),
            decimal.Round(vatRate, 2), issuedAt, issuedAt.AddDays(paymentTermDays));
    }

    public void MarkPaid(DateTimeOffset now)
    {
        if (Status != PaymentStatus.Open)
            throw new InvalidStateTransitionException($"A {Status} invoice cannot be marked as paid.");

        Status = PaymentStatus.Paid;
        PaidAt = now.ToUniversalTime();
    }

    /// <summary>Takes back a payment that was recorded by mistake.</summary>
    public void Reopen()
    {
        if (Status != PaymentStatus.Paid)
            throw new InvalidStateTransitionException($"A {Status} invoice cannot be reopened.");

        Status = PaymentStatus.Open;
        PaidAt = null;
    }

    public void Cancel()
    {
        if (Status != PaymentStatus.Open)
            throw new InvalidStateTransitionException($"A {Status} invoice cannot be cancelled.");

        Status = PaymentStatus.Cancelled;
    }
}

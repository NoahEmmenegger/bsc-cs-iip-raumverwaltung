using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Common;

namespace RoomManagement.Domain.Tests.Billing;

public class InvoiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddHours(2);
    private static readonly DateTimeOffset After = End.AddMinutes(5);

    private static Booking CheckedInBooking()
    {
        var booking = Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, End);
        booking.CheckIn(Start);
        return booking;
    }

    private static Booking CheckedOutAt(DateTimeOffset when)
    {
        var booking = CheckedInBooking();
        booking.CheckOut(when);
        return booking;
    }

    // ---- issuing ----

    [Fact]
    public void Issue_ForABookingThatRanToItsEnd_ChargesTheBookedTime()
    {
        var booking = CheckedInBooking();

        var invoice = Invoice.Issue(booking, 30m, After, 12);

        Assert.Equal(booking.Id, invoice.BookingId);
        Assert.Equal(booking.UserId, invoice.UserId);
        Assert.Equal(booking.RoomId, invoice.RoomId);
        Assert.Equal(120, invoice.BilledMinutes);
        Assert.Equal(60.00m, invoice.Amount);
        Assert.Equal(30m, invoice.HourlyRate);
        Assert.Equal("CHF", invoice.Currency);
        Assert.Equal(Start, invoice.PeriodStart);
        Assert.Equal(End, invoice.PeriodEnd);
        Assert.Equal(After, invoice.IssuedAt);
    }

    [Fact]
    public void Issue_AfterAnEarlyCheckOut_ChargesOnlyTheTimeThatWasUsed()
    {
        var booking = CheckedOutAt(Start.AddMinutes(30));

        var invoice = Invoice.Issue(booking, 30m, Start.AddMinutes(31), 1);

        Assert.Equal(30, invoice.BilledMinutes);
        Assert.Equal(15.00m, invoice.Amount);
        Assert.Equal(Start.AddMinutes(30), invoice.PeriodEnd);
    }

    [Fact]
    public void Issue_StartsOpenWithANumber()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);

        Assert.Equal(PaymentStatus.Open, invoice.Status);
        Assert.Null(invoice.PaidAt);
        Assert.Equal("2026-00001", invoice.Number);
        Assert.Equal(1, invoice.Sequence);
        Assert.Equal(After.AddDays(30), invoice.DueAt);
    }

    [Fact]
    public void Issue_NumbersTheInvoiceByYearAndSequence()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 12);

        Assert.Equal("2026-00012", invoice.Number);
        Assert.Equal(12, invoice.Sequence);
    }

    [Fact]
    public void Issue_GivesEveryInvoiceItsOwnNumber()
    {
        var booking = CheckedInBooking();

        Assert.NotEqual(Invoice.Issue(booking, 30m, After, 12).Number, Invoice.Issue(booking, 30m, After, 13).Number);
    }

    [Fact]
    public void Issue_WhileTheUseIsStillRunning_Throws()
    {
        var booking = CheckedInBooking();

        Assert.Throws<InvalidStateTransitionException>(() => Invoice.Issue(booking, 30m, Start.AddHours(1), 1));
    }

    [Fact]
    public void Issue_ForABookingThatWasNeverUsed_Throws()
    {
        var booked = Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, End);
        var cancelled = Booking.Create(Guid.NewGuid(), Guid.NewGuid(), Start, End);
        cancelled.Cancel();

        Assert.Throws<InvalidStateTransitionException>(() => Invoice.Issue(booked, 30m, After, 1));
        Assert.Throws<InvalidStateTransitionException>(() => Invoice.Issue(cancelled, 30m, After, 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Issue_WithoutARate_Throws(int rate) =>
        Assert.Throws<DomainException>(() => Invoice.Issue(CheckedInBooking(), rate, After, 1));

    [Fact]
    public void Issue_KeepsTheFiguresWhenTheBookingChangesLater()
    {
        var booking = CheckedInBooking();
        var invoice = Invoice.Issue(booking, 30m, After, 12);

        booking.CheckOut(After); // already over: keeps its end, and the invoice is not touched

        Assert.Equal(60.00m, invoice.Amount);
    }

    // ---- payment status ----

    [Fact]
    public void MarkPaid_RecordsThePayment()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);

        invoice.MarkPaid(After.AddDays(3));

        Assert.Equal(PaymentStatus.Paid, invoice.Status);
        Assert.Equal(After.AddDays(3), invoice.PaidAt);
    }

    [Fact]
    public void MarkPaid_Twice_Throws()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);
        invoice.MarkPaid(After);

        Assert.Throws<InvalidStateTransitionException>(() => invoice.MarkPaid(After));
    }

    [Fact]
    public void Reopen_TakesBackAPayment()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);
        invoice.MarkPaid(After);

        invoice.Reopen();

        Assert.Equal(PaymentStatus.Open, invoice.Status);
        Assert.Null(invoice.PaidAt);
    }

    [Fact]
    public void Reopen_AnOpenInvoice_Throws() =>
        Assert.Throws<InvalidStateTransitionException>(() => Invoice.Issue(CheckedInBooking(), 30m, After, 1).Reopen());

    [Fact]
    public void Cancel_WithdrawsAnOpenInvoice()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);

        invoice.Cancel();

        Assert.Equal(PaymentStatus.Cancelled, invoice.Status);
    }

    [Fact]
    public void Cancel_APaidInvoice_Throws()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);
        invoice.MarkPaid(After);

        Assert.Throws<InvalidStateTransitionException>(() => invoice.Cancel());
    }

    [Fact]
    public void ACancelledInvoice_CanNeitherBePaidNorReopened()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);
        invoice.Cancel();

        Assert.Throws<InvalidStateTransitionException>(() => invoice.MarkPaid(After));
        Assert.Throws<InvalidStateTransitionException>(() => invoice.Reopen());
        Assert.Throws<InvalidStateTransitionException>(() => invoice.Cancel());
    }

    // ---- value added tax and due date ----

    [Fact]
    public void Issue_WithoutAVatRate_ContainsNoVat()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1);

        Assert.Equal(0m, invoice.VatRate);
        Assert.Equal(0m, invoice.VatAmount);
        Assert.Equal(invoice.Amount, invoice.NetAmount);
    }

    [Fact]
    public void Issue_WithAVatRate_ComputesTheVatThatTheAmountContains()
    {
        // 108.10 including 8.1 % is 100.00 plus 8.10.
        var invoice = Invoice.Issue(CheckedInBooking(), 54.05m, After, 1, vatRate: 8.1m);

        Assert.Equal(108.10m, invoice.Amount);
        Assert.Equal(8.1m, invoice.VatRate);
        Assert.Equal(8.10m, invoice.VatAmount);
        Assert.Equal(100.00m, invoice.NetAmount);
    }

    [Fact]
    public void VatAmount_IsRoundedToWholeRappen()
    {
        // 30.00 including 8.1 % contains 2.2479... of VAT.
        var invoice = Invoice.Issue(CheckedInBooking(), 15m, After, 1, vatRate: 8.1m);

        Assert.Equal(2.25m, invoice.VatAmount);
        Assert.Equal(invoice.Amount, invoice.NetAmount + invoice.VatAmount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Issue_VatRateOutOfRange_Throws(int rate) =>
        Assert.Throws<DomainException>(() => Invoice.Issue(CheckedInBooking(), 30m, After, 1, vatRate: rate));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Issue_SequenceMustBePositive_Throws(long sequence) =>
        Assert.Throws<DomainException>(() => Invoice.Issue(CheckedInBooking(), 30m, After, sequence));

    [Fact]
    public void Issue_SetsTheDueDateByThePaymentTerm()
    {
        var invoice = Invoice.Issue(CheckedInBooking(), 30m, After, 1, paymentTermDays: 10);

        Assert.Equal(After.AddDays(10), invoice.DueAt);
    }

    [Fact]
    public void Issue_NegativePaymentTerm_Throws() =>
        Assert.Throws<DomainException>(() => Invoice.Issue(CheckedInBooking(), 30m, After, 1, paymentTermDays: -1));
}

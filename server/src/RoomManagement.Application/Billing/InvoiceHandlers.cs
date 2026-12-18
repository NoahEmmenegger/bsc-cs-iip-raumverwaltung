using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Billing;

internal static class BillingErrors
{
    public static Error InvoiceNotFound(Guid id) => Error.NotFound("invoice_not_found", $"Invoice '{id}' was not found.");

    public static Error NotBillable(Booking booking) => Error.Conflict(
        "booking_not_billable",
        $"Booking '{booking.Id}' cannot be invoiced yet: the room must have been used and the use must be over.");

    public static Error FreeOfCharge(Guid roomId) =>
        Error.Conflict("room_free_of_charge", $"Room '{roomId}' has no hourly rate, so its bookings are not invoiced.");

    public static Error AlreadyInvoiced(Guid bookingId) =>
        Error.Conflict("invoice_exists", $"Booking '{bookingId}' has already been invoiced.");

    public static Error InvalidState(string message) => Error.Conflict("invoice_invalid_state", message);
}

internal static class InvoiceAccess
{
    /// <summary>Invoices are run by facility managers and admins; a user may look at their own.</summary>
    public static readonly UserRole[] Managers = [UserRole.FacilityManager];

    /// <summary>Everybody who has a login; what they get to see is narrowed down by whose it is.</summary>
    public static readonly UserRole[] AnyUser = [UserRole.Member, UserRole.FacilityManager];
}

/// <summary>Calculates what a booking costs: its duration, charged by the hourly rate of its room.</summary>
public sealed class GetBookingCostHandler(
    IBookingRepository bookings, IRoomRepository rooms, IInvoiceRepository invoices, IClock clock)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<BookingCostDto>> HandleAsync(Guid bookingId, Actor? actor, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetByIdAsync(bookingId, cancellationToken);
        if (booking is null)
            return BookingErrors.NotFound(bookingId);
        if (UserAccessPolicy.CheckOwner(actor, booking.UserId, UserRole.FacilityManager) is { } denied)
            return denied;

        var room = await rooms.GetByIdAsync(booking.RoomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(booking.RoomId);

        var invoice = await invoices.GetByBookingIdAsync(bookingId, cancellationToken);

        // An invoice fixes the figures at the time it was issued; without one the room's current rate applies.
        if (invoice is not null)
            return new BookingCostDto(
                bookingId, invoice.HourlyRate, invoice.BilledMinutes, invoice.Amount, invoice.Currency, true, invoice.Id);

        // A booking that was cancelled, or that nobody used, costs nothing.
        var isNothing = booking.Status == BookingStatus.Cancelled;
        var duration = isNothing ? TimeSpan.Zero : booking.Duration;

        return new BookingCostDto(
            bookingId, room.HourlyRate, UsageCost.BilledMinutes(duration), UsageCost.Calculate(room.HourlyRate, duration),
            UsageCost.Currency, isNothing || booking.IsBillable(clock.UtcNow), null);
    }
}

/// <summary>Invoices one booking whose usage is over.</summary>
public sealed class IssueInvoiceHandler(
    IBookingRepository bookings, IRoomRepository rooms, IInvoiceRepository invoices, IUnitOfWork unitOfWork, IClock clock,
    BillingSettings settings)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<InvoiceDto>> HandleAsync(Guid bookingId, Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.Managers) is { } denied)
            return denied;

        var booking = await bookings.GetByIdAsync(bookingId, cancellationToken);
        if (booking is null)
            return BookingErrors.NotFound(bookingId);
        if (await invoices.GetByBookingIdAsync(bookingId, cancellationToken) is not null)
            return BillingErrors.AlreadyInvoiced(bookingId);

        var room = await rooms.GetByIdAsync(booking.RoomId, cancellationToken);
        if (room is null)
            return RoomErrors.NotFound(booking.RoomId);
        if (room.HourlyRate <= 0)
            return BillingErrors.FreeOfCharge(room.Id);
        if (!booking.IsBillable(clock.UtcNow))
            return BillingErrors.NotBillable(booking);

        var invoice = Invoice.Issue(
            booking, room.HourlyRate, clock.UtcNow, await invoices.NextSequenceAsync(cancellationToken),
            settings.VatRate, settings.PaymentTermDays);
        invoices.Add(invoice);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DataConflictException ex) when (ex.Code == "invoice_exists")
        {
            // Two requests invoiced the same booking at the same time; the database let only one through.
            return BillingErrors.AlreadyInvoiced(bookingId);
        }

        return InvoiceDto.From(invoice);
    }
}

/// <summary>Invoices every booking that was used, is over, belongs to a room with a rate and has no invoice yet.</summary>
public sealed class IssueDueInvoicesHandler(
    IBookingRepository bookings, IRoomRepository rooms, IInvoiceRepository invoices, IUnitOfWork unitOfWork, IClock clock,
    BillingSettings settings)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<IssueDueInvoicesResultDto>> HandleAsync(Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.Managers) is { } denied)
            return denied;

        var now = clock.UtcNow;

        // Only bookings that began before now can be over.
        var candidates = (await bookings.ListAsync(null, null, null, now, false, cancellationToken))
            .Where(b => b.IsBillable(now))
            .ToList();
        var alreadyInvoiced = await invoices.GetInvoicedBookingIdsAsync(candidates.Select(b => b.Id).ToList(), cancellationToken);
        var rates = (await rooms.ListAsync(null, false, cancellationToken)).ToDictionary(r => r.Id, r => r.HourlyRate);

        var issued = new List<Invoice>();
        foreach (var booking in candidates.Where(b => !alreadyInvoiced.Contains(b.Id)))
        {
            if (!rates.TryGetValue(booking.RoomId, out var rate) || rate <= 0)
                continue;

            var invoice = Invoice.Issue(
                booking, rate, now, await invoices.NextSequenceAsync(cancellationToken), settings.VatRate,
                settings.PaymentTermDays);
            invoices.Add(invoice);
            issued.Add(invoice);
        }

        if (issued.Count > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        return new IssueDueInvoicesResultDto(issued.Select(InvoiceDto.From).ToList());
    }
}

public sealed class GetInvoiceHandler(IInvoiceRepository invoices)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<InvoiceDto>> HandleAsync(Guid id, Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.AnyUser) is { } loginRequired)
            return loginRequired;

        var invoice = await invoices.GetByIdAsync(id, cancellationToken);
        if (invoice is null)
            return BillingErrors.InvoiceNotFound(id);
        if (UserAccessPolicy.CheckOwner(actor, invoice.UserId, UserRole.FacilityManager) is { } denied)
            return denied;

        return InvoiceDto.From(invoice);
    }
}

public sealed class ListInvoicesHandler(IInvoiceRepository invoices, IValidator<ListInvoicesQuery> validator)
{
    /// <summary>
    /// Facility managers and admins see everyone's invoices, optionally of one user; everybody else sees their own, and a
    /// request for another user's invoices is refused.
    /// </summary>
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<IReadOnlyList<InvoiceDto>>> HandleAsync(
        ListInvoicesQuery query, Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.AnyUser) is { } denied)
            return denied;
        if (await validator.ValidateToErrorAsync(query, cancellationToken) is { } validationError)
            return validationError;

        var userId = query.UserId;
        if (actor!.Role == UserRole.Member)
        {
            if (userId is { } other && other != actor.UserId)
                return UserAccessPolicy.CheckOwner(actor, other)!;

            userId = actor.UserId;
        }

        var list = await invoices.ListAsync(userId, query.Status, cancellationToken);
        return Result<IReadOnlyList<InvoiceDto>>.Success(list.Select(InvoiceDto.From).ToList());
    }
}

/// <summary>Records that an invoice was paid, takes a payment back, or withdraws the invoice.</summary>
public sealed class ChangePaymentStatusHandler(IInvoiceRepository invoices, IUnitOfWork unitOfWork, IClock clock)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public Task<Result<InvoiceDto>> MarkPaidAsync(Guid id, Actor? actor, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, invoice => invoice.MarkPaid(clock.UtcNow), cancellationToken);

    /// <inheritdoc cref="MarkPaidAsync"/>
    public Task<Result<InvoiceDto>> ReopenAsync(Guid id, Actor? actor, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, invoice => invoice.Reopen(), cancellationToken);

    /// <inheritdoc cref="MarkPaidAsync"/>
    public Task<Result<InvoiceDto>> CancelAsync(Guid id, Actor? actor, CancellationToken cancellationToken) =>
        ChangeAsync(id, actor, invoice => invoice.Cancel(), cancellationToken);

    private async Task<Result<InvoiceDto>> ChangeAsync(
        Guid id, Actor? actor, Action<Invoice> change, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.Managers) is { } denied)
            return denied;

        var invoice = await invoices.GetByIdAsync(id, cancellationToken);
        if (invoice is null)
            return BillingErrors.InvoiceNotFound(id);

        try
        {
            change(invoice);
        }
        catch (InvalidStateTransitionException ex)
        {
            return BillingErrors.InvalidState(ex.Message);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return InvoiceDto.From(invoice);
    }
}

/// <summary>Produces the invoice as a PDF file.</summary>
public sealed class GetInvoicePdfHandler(
    IInvoiceRepository invoices, IRoomRepository rooms, IUserRepository users, IInvoicePdfRenderer renderer)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result<InvoicePdfDto>> HandleAsync(Guid id, Actor? actor, CancellationToken cancellationToken)
    {
        if (UserAccessPolicy.CheckRole(actor, InvoiceAccess.AnyUser) is { } loginRequired)
            return loginRequired;

        var invoice = await invoices.GetByIdAsync(id, cancellationToken);
        if (invoice is null)
            return BillingErrors.InvoiceNotFound(id);
        if (UserAccessPolicy.CheckOwner(actor, invoice.UserId, UserRole.FacilityManager) is { } denied)
            return denied;

        var room = await rooms.GetByIdAsync(invoice.RoomId, cancellationToken);
        var user = await users.GetByIdAsync(invoice.UserId, cancellationToken);
        if (room is null || user is null)
            return BillingErrors.InvoiceNotFound(id);

        var pdf = renderer.Render(new InvoiceDocument(invoice, room.Name, room.Building, user.DisplayName, user.Email));
        return new InvoicePdfDto($"Rechnung-{invoice.Number}.pdf", pdf);
    }
}

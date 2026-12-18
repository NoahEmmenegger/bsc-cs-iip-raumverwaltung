using System.Security.Claims;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Billing;
using RoomManagement.Domain.Billing;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.Endpoints;

internal static class BillingEndpoints
{
    public static RouteGroupBuilder MapBillingEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/bookings/{id:guid}/cost", async (
                    Guid id, ClaimsPrincipal user, GetBookingCostHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct)).ToHttpResult(cost => Results.Ok(cost)))
            .WithTags("Billing")
            .WithName("GetBookingCost")
            .WithSummary("Calculates what a booking costs: the minutes of use (every begun minute counts) at the room's hourly rate.")
            .WithDescription(
                "After an early check-out the booking ends at the check-out, so only the time that was used is charged. " +
                "'isFinal' is false while the booking can still change. For the user whose booking it is, facility " +
                "managers and admins.")
            .Produces<BookingCostDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        api.MapPost("/bookings/{id:guid}/invoice", async (
                    Guid id, ClaimsPrincipal user, IssueInvoiceHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct))
                .ToHttpResult(invoice => Results.CreatedAtRoute("GetInvoice", new { id = invoice.Id }, invoice)))
            .WithTags("Billing")
            .WithName("IssueInvoice")
            .WithSummary("Issues the invoice for a booking whose use is over.")
            .WithDescription(
                "The room must have been used (checked in, or checked out) and the use must be over, and the room must " +
                "have an hourly rate. A booking is invoiced once. For facility managers and admins.")
            .Produces<InvoiceDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var invoices = api.MapGroup("/invoices").WithTags("Billing");

        invoices.MapPost("/issue-due", async (ClaimsPrincipal user, IssueDueInvoicesHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(user.GetActor(), ct)).ToHttpResult(result => Results.Ok(result)))
            .WithName("IssueDueInvoices")
            .WithSummary("Issues the invoices of all bookings that were used, are over, have a room with an hourly rate, and have no invoice yet.")
            .WithDescription("For facility managers and admins.")
            .Produces<IssueDueInvoicesResultDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        invoices.MapGet("/", async (
                    Guid? userId, PaymentStatus? status, ClaimsPrincipal user, ListInvoicesHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(new ListInvoicesQuery(userId, status), user.GetActor(), ct))
                .ToHttpResult(list => Results.Ok(list)))
            .WithName("ListInvoices")
            .WithSummary("Lists invoices, the newest first; optionally of one user and/or with one payment status.")
            .WithDescription("Facility managers and admins see all invoices; everybody else sees their own.")
            .Produces<IReadOnlyList<InvoiceDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        invoices.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, GetInvoiceHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct)).ToHttpResult(invoice => Results.Ok(invoice)))
            .WithName("GetInvoice")
            .WithSummary("Gets one invoice. For the user it is addressed to, facility managers and admins.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        invoices.MapGet("/{id:guid}/pdf", async (Guid id, ClaimsPrincipal user, GetInvoicePdfHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct))
                .ToHttpResult(pdf => Results.File(pdf.Content, "application/pdf", pdf.FileName)))
            .WithName("GetInvoicePdf")
            .WithSummary("Downloads the invoice as a PDF. For the user it is addressed to, facility managers and admins.")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        invoices.MapPost("/{id:guid}/pay", async (
                    Guid id, ClaimsPrincipal user, ChangePaymentStatusHandler handler, CancellationToken ct) =>
                (await handler.MarkPaidAsync(id, user.GetActor(), ct)).ToHttpResult(invoice => Results.Ok(invoice)))
            .WithName("MarkInvoicePaid")
            .WithSummary("Records that an open invoice was paid.")
            .WithDescription("For facility managers and admins.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        invoices.MapPost("/{id:guid}/reopen", async (
                    Guid id, ClaimsPrincipal user, ChangePaymentStatusHandler handler, CancellationToken ct) =>
                (await handler.ReopenAsync(id, user.GetActor(), ct)).ToHttpResult(invoice => Results.Ok(invoice)))
            .WithName("ReopenInvoice")
            .WithSummary("Takes back a payment that was recorded by mistake; the invoice is open again.")
            .WithDescription("For facility managers and admins.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        invoices.MapPost("/{id:guid}/cancel", async (
                    Guid id, ClaimsPrincipal user, ChangePaymentStatusHandler handler, CancellationToken ct) =>
                (await handler.CancelAsync(id, user.GetActor(), ct)).ToHttpResult(invoice => Results.Ok(invoice)))
            .WithName("CancelInvoice")
            .WithSummary("Withdraws an open invoice. It is kept as a record, but nothing is owed.")
            .WithDescription("For facility managers and admins.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }
}

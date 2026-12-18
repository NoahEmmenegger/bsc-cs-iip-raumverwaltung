using RoomManagement.Domain.Billing;

namespace RoomManagement.Application.Billing;

/// <summary>Everything that is printed on an invoice.</summary>
public sealed record InvoiceDocument(Invoice Invoice, string RoomName, string Building, string CustomerName, string CustomerEmail);

/// <summary>Turns an invoice into a PDF file.</summary>
public interface IInvoicePdfRenderer
{
    byte[] Render(InvoiceDocument document);
}

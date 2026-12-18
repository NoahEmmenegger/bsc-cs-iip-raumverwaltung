using System.Text;
using RoomManagement.Application.Billing;

namespace RoomManagement.Application.Tests.Fakes;

/// <summary>Remembers what it was asked to print and returns bytes that name the invoice.</summary>
public sealed class FakeInvoicePdfRenderer : IInvoicePdfRenderer
{
    public InvoiceDocument? Last { get; private set; }

    public byte[] Render(InvoiceDocument document)
    {
        Last = document;
        return Encoding.ASCII.GetBytes($"%PDF-fake {document.Invoice.Number}");
    }
}

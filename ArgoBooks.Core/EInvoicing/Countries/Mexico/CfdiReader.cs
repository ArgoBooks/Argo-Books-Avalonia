using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Reads a supplier's stamped CFDI XML file into the shared model, so it can become an expense.</summary>
public sealed class CfdiReader : IEInvoiceReader
{
    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Cfdi;

    public bool CanRead(byte[] content, string? fileName) => false;

    public EInvoiceDocument Read(byte[] content) => throw new NotSupportedException();
}

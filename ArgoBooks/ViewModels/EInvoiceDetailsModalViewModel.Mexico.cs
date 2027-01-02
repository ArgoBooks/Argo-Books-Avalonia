using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.ViewModels;

/// <summary>Mexico in the details window: the download is the stamped XML.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    /// <summary>The file the download saves, or null when there is none.</summary>
    // A Mexican CFDI is the XML the SAT stamped, so its download is that XML and there is none before stamping; elsewhere it is the file sent.
    public static (string Name, byte[] Content)? DownloadOf(EInvoiceRecord? record)
    {
        if (record?.Country == EInvoiceCountry.Mexico)
            return CfdiStamp.Receipt(record) is { } cfdi ? (CfdiStamp.FileNameOf(record, cfdi), cfdi.Content) : null;
        return record?.File is { } file ? (record.FileName ?? "e-invoice.xml", file) : null;
    }
}

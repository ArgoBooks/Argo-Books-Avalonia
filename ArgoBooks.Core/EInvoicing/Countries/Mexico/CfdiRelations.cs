using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Which earlier CFDIs a new one relates to: the invoice a credit or debit note corrects, or the CFDI a replacement replaces.</summary>
public static class CfdiRelations
{
    public static IReadOnlyList<CfdiRelation> For(CompanyData data, EInvoiceDocument document) => [];
}

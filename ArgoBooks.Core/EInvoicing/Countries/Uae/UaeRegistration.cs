using ArgoBooks.Core.EInvoicing.Emirati;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterUae(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new UaeModule());
}

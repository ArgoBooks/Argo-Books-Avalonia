using ArgoBooks.Core.EInvoicing.Brazilian;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterBrazil(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new BrazilModule());
}

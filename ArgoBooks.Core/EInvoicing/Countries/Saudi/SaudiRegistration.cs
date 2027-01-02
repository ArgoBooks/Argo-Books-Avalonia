using ArgoBooks.Core.EInvoicing.Saudi;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterSaudiArabia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new SaudiModule());
}

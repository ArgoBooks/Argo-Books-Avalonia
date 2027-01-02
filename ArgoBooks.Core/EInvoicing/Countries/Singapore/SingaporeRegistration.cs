using ArgoBooks.Core.EInvoicing.Singapore;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterSingapore(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new SingaporeModule());
}

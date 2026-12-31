using ArgoBooks.Core.EInvoicing.Slovak;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterSlovakia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new SlovakiaModule());
}

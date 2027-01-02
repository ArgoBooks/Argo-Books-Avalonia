using ArgoBooks.Core.EInvoicing.Spanish;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterSpain(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new SpainModule());
}

using ArgoBooks.Core.EInvoicing.Colombian;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterColombia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new ColombiaModule());
}

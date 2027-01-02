using ArgoBooks.Core.EInvoicing.Pakistani;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterPakistan(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new PakistanModule());
}

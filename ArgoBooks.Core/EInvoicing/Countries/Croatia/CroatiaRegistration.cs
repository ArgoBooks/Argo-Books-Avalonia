using ArgoBooks.Core.EInvoicing.Croatian;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterCroatia(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers) => modules.Add(new CroatiaModule());
}

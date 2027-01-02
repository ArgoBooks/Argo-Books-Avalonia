using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterCore(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
    {
        readers.Add(new UblReader());
        readers.Add(new CiiReader());
    }
}

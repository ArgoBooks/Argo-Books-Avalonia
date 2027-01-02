using ArgoBooks.Core.EInvoicing.Greek;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterGreece(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
    {
        modules.Add(new GreeceModule());
        readers.Add(new MyDataReader());
    }
}

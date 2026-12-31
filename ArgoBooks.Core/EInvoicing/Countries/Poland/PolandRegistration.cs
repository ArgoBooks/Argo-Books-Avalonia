using ArgoBooks.Core.EInvoicing.Poland;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterPoland(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
    {
        modules.Add(new PolandModule());
        readers.Add(new Fa3Reader());
    }
}

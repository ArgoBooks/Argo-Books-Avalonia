using ArgoBooks.Core.EInvoicing.Mexican;

namespace ArgoBooks.Core.EInvoicing.Routes;

public static partial class EInvoiceModules
{
    static partial void RegisterMexico(List<IEInvoiceCountryModule> modules, List<IEInvoiceReader> readers)
    {
        modules.Add(new MexicoModule());
        readers.Add(new CfdiReader());
    }
}

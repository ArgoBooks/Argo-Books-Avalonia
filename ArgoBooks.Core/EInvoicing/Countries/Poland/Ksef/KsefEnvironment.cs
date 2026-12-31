using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Poland.Ksef;

/// <summary>KSeF's three systems: TEST takes made-up data and self-signed certificates, DEMO is pre-production with real sign-in, PROD is live.</summary>
public enum KsefSystem
{
    Test,
    Demo,
    Production
}

/// <summary>The addresses of each KSeF system, from the Ministry of Finance's API 2.0 documentation (srodowiska.md and kody-qr.md).</summary>
public static class KsefEnvironments
{
    public static KsefSystem For(EInvoiceEnvironment environment, PolandEInvoiceSettings? settings) =>
        environment == EInvoiceEnvironment.Production ? KsefSystem.Production : settings?.UseDemo == true ? KsefSystem.Demo : KsefSystem.Test;

    public static Uri ApiBase(KsefSystem system) => new(system switch
    {
        KsefSystem.Production => "https://api.ksef.mf.gov.pl/v2/",
        KsefSystem.Demo => "https://api-demo.ksef.mf.gov.pl/v2/",
        _ => "https://api-test.ksef.mf.gov.pl/v2/"
    });

    /// <summary>Where QR code I and QR code II point.</summary>
    public static string QrBase(KsefSystem system) => system switch
    {
        KsefSystem.Production => "https://qr.ksef.mf.gov.pl",
        KsefSystem.Demo => "https://qr-demo.ksef.mf.gov.pl",
        _ => "https://qr-test.ksef.mf.gov.pl"
    };
}

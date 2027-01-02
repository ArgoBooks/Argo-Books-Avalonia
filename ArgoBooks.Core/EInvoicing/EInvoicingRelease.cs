namespace ArgoBooks.Core.EInvoicing;

/// <summary>Which countries' e-invoicing is switched on. A country is switched on once its live test with a real business passes.</summary>
public static class EInvoicingRelease
{
    public static bool Poland { get; internal set; }
    public static bool Hungary { get; internal set; }

    /// <summary>Italy with the XML export for upload in Fatture e Corrispettivi.</summary>
    public static bool Italy { get; internal set; } = true;

    /// <summary>Italy's live route from the business's own PEC mailbox, which SdI offers no test channel for.</summary>
    public static bool ItalyPec { get; internal set; }

    public static bool Greece { get; internal set; }

    /// <summary>Romania with the checked file for upload in SPV.</summary>
    public static bool Romania { get; internal set; } = true;

    /// <summary>Romania's live upload with the business's own qualified certificate.</summary>
    public static bool RomaniaCertificate { get; internal set; }

    public static bool Croatia { get; internal set; }
    public static bool Slovakia { get; internal set; }

    /// <summary>German XRechnung and ZUGFeRD files, which need no outside service.</summary>
    public static bool Germany { get; internal set; } = true;

    /// <summary>Mexican CFDI stamped through the business's own Facturapi account.</summary>
    public static bool Mexico { get; internal set; }

    /// <summary>Spanish VERI*FACTU records sent to the AEAT with the business's own electronic certificate.</summary>
    public static bool Spain { get => Services.Spain.SpainRelease.Ready; internal set => Services.Spain.SpainRelease.Ready = value; }

    /// <summary>Supplier CFDI XML files added as expenses, which needs no outside service and works while stamping is off.</summary>
    public static bool MexicoReceived { get; internal set; } = true;

    /// <summary>Peruvian facturas, boletas and notes issued through the business's own Nubefact account.</summary>
    public static bool Peru { get => Peruvian.PeruRelease.Ready; internal set => Peruvian.PeruRelease.Ready = value; }

    /// <summary>Chilean DTEs signed with the business's own certificate and folios and sent to the SII through its own SimpleAPI account.</summary>
    public static bool Chile { get => Chilean.ChileRelease.Ready; internal set => Chilean.ChileRelease.Ready = value; }

    public static bool IsOn(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => Poland,
        EInvoiceCountry.Hungary => Hungary,
        EInvoiceCountry.Italy => Italy,
        EInvoiceCountry.Greece => Greece,
        EInvoiceCountry.Romania => Romania,
        EInvoiceCountry.Croatia => Croatia,
        EInvoiceCountry.Slovakia => Slovakia,
        EInvoiceCountry.Mexico => Mexico,
        EInvoiceCountry.Peru => Peru,
        EInvoiceCountry.Chile => Chile,
        EInvoiceCountry.Spain => Spain,
        _ => Germany
    };

    internal static void Set(EInvoiceCountry country, bool on)
    {
        switch (country)
        {
            case EInvoiceCountry.Poland: Poland = on; break;
            case EInvoiceCountry.Hungary: Hungary = on; break;
            case EInvoiceCountry.Italy: Italy = on; break;
            case EInvoiceCountry.Greece: Greece = on; break;
            case EInvoiceCountry.Romania: Romania = on; break;
            case EInvoiceCountry.Croatia: Croatia = on; break;
            case EInvoiceCountry.Slovakia: Slovakia = on; break;
            case EInvoiceCountry.Mexico: Mexico = on; break;
            case EInvoiceCountry.Peru: Peru = on; break;
            case EInvoiceCountry.Chile: Chile = on; break;
            case EInvoiceCountry.Spain: Spain = on; break;
            default: Germany = on; break;
        }
    }
}

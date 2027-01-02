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

    /// <summary>French e-invoices, statuses and e-reporting through a registered platform, on the business's own account.</summary>
    public static bool France { get; internal set; }

    /// <summary>Saudi invoices signed by Argo and cleared or reported through ZATCA's Fatoora, with the business's own certificate.</summary>
    public static bool SaudiArabia { get => Services.Gulf.SaudiRelease.Ready; internal set => Services.Gulf.SaudiRelease.Ready = value; }

    /// <summary>UAE e-invoices through an accredited service provider, on the business's own account.</summary>
    public static bool UnitedArabEmirates { get => Services.Gulf.UaeRelease.Ready; internal set => Services.Gulf.UaeRelease.Ready = value; }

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
        EInvoiceCountry.France => France,
        EInvoiceCountry.Spain => Spain,
        EInvoiceCountry.SaudiArabia => SaudiArabia,
        EInvoiceCountry.UnitedArabEmirates => UnitedArabEmirates,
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
            case EInvoiceCountry.France: France = on; break;
            case EInvoiceCountry.Spain: Spain = on; break;
            case EInvoiceCountry.SaudiArabia: SaudiArabia = on; break;
            case EInvoiceCountry.UnitedArabEmirates: UnitedArabEmirates = on; break;
            default: Germany = on; break;
        }
    }
}

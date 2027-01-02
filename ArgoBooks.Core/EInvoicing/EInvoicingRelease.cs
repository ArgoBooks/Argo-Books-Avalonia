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
    /// <summary>Brazilian NFS-e issued through the national system (Sefin Nacional) with the business's own e-CNPJ certificate.</summary>
    public static bool Brazil { get => Services.Brazil.BrazilRelease.Ready; internal set => Services.Brazil.BrazilRelease.Ready = value; }

    /// <summary>Pakistani sales tax invoices posted to FBR Digital Invoicing with the business's own token, through PRAL as its integrator.</summary>
    public static bool Pakistan { get => Services.Pakistan.PakistanRelease.Ready; internal set => Services.Pakistan.PakistanRelease.Ready = value; }

    /// <summary>Supplier CFDI XML files added as expenses, which needs no outside service and works while stamping is off.</summary>
    public static bool MexicoReceived { get; internal set; } = true;

    /// <summary>Colombian factura electrónica validated through the business's own proveedor tecnológico account.</summary>
    public static bool Colombia { get => Services.Colombia.ColombiaRelease.Ready; internal set => Services.Colombia.ColombiaRelease.Ready = value; }

    /// <summary>Singapore's InvoiceNow through the business's own account at an IMDA-accredited Peppol access point, released with the rest of Singapore's GST.</summary>
    public static bool Singapore
    {
        get => Services.SgPhRelease.Ready;
        internal set => Services.SgPhRelease.Ready = value;
    }

    /// <summary>French e-invoices, statuses and e-reporting through a registered platform, on the business's own account.</summary>
    public static bool France { get; internal set; }

    /// <summary>Peruvian facturas, boletas and notes issued through the business's own Nubefact account.</summary>
    public static bool Peru { get => Peruvian.PeruRelease.Ready; internal set => Peruvian.PeruRelease.Ready = value; }

    /// <summary>Chilean DTEs signed with the business's own certificate and folios and sent to the SII through its own SimpleAPI account.</summary>
    public static bool Chile { get => Chilean.ChileRelease.Ready; internal set => Chilean.ChileRelease.Ready = value; }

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
        EInvoiceCountry.Colombia => Colombia,
        EInvoiceCountry.France => France,
        EInvoiceCountry.Peru => Peru,
        EInvoiceCountry.Chile => Chile,
        EInvoiceCountry.Spain => Spain,
        EInvoiceCountry.Singapore => Singapore,
        EInvoiceCountry.Brazil => Brazil,
        EInvoiceCountry.Pakistan => Pakistan,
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
            case EInvoiceCountry.Colombia: Colombia = on; break;
            case EInvoiceCountry.France: France = on; break;
            case EInvoiceCountry.Peru: Peru = on; break;
            case EInvoiceCountry.Chile: Chile = on; break;
            case EInvoiceCountry.Spain: Spain = on; break;
            case EInvoiceCountry.Singapore: Singapore = on; break;
            case EInvoiceCountry.Brazil: Brazil = on; break;
            case EInvoiceCountry.Pakistan: Pakistan = on; break;
            case EInvoiceCountry.SaudiArabia: SaudiArabia = on; break;
            case EInvoiceCountry.UnitedArabEmirates: UnitedArabEmirates = on; break;
            default: Germany = on; break;
        }
    }
}

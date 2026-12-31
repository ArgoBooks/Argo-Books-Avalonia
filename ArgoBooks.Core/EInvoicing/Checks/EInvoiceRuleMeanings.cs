using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Checks;

/// <summary>What a rule means in plain English, the steps that fix it and the field they start at; the words are translated when shown.</summary>
internal sealed record EInvoiceRuleMeaning(string Meaning, string[] Steps, EInvoiceFieldTarget? Target = null, string? Name = null);

/// <summary>The plain meaning of every rule Argo checks, grouped by what fixes it.</summary>
internal static class EInvoiceRuleMeanings
{
    private static EInvoiceRuleMeaning M(string meaning, string step, EInvoiceFieldTarget? target = null, string? name = null) =>
        new(meaning, [step], target, name);

    private static readonly EInvoiceRuleMeaning Amounts = M(
        "The amounts in the file don't add up the way the e-invoice standard checks them.",
        "Save the invoice again so Argo works the amounts out afresh. If the file came from a supplier, ask them for a corrected one.");

    private static readonly EInvoiceRuleMeaning FileShape = M(
        "The file is missing something the e-invoice standard always needs.",
        "Create the e-invoice again. If the file came from a supplier, ask them for a corrected one.");

    private static readonly EInvoiceRuleMeaning General = M(
        "The invoice doesn't meet one of the e-invoice standard's rules.",
        "Read the rule's wording below and correct the detail it names.");

    private static readonly EInvoiceRuleMeaning SellerName = M("Your company name is missing.", "Enter your company name in Company settings.", EInvoiceFieldTarget.Company, "Name");
    private static readonly EInvoiceRuleMeaning SellerCountry = M("Your company address has no country.", "Choose your country in Company settings.", EInvoiceFieldTarget.Company, "Country");
    private static readonly EInvoiceRuleMeaning SellerStreet = M("Your company address has no street.", "Enter your street address in Company settings.", EInvoiceFieldTarget.Company, "Address");
    private static readonly EInvoiceRuleMeaning SellerCity = M("Your company address has no city.", "Enter your city in Company settings.", EInvoiceFieldTarget.Company, "City");
    private static readonly EInvoiceRuleMeaning SellerPostCode = M("Your company address has no postal code.", "Enter your postal code in Company settings.", EInvoiceFieldTarget.Company, "PostalCode");
    private static readonly EInvoiceRuleMeaning SellerContact = M("Your company's contact name, phone number or email is missing.", "Enter your phone number and email in Company settings.", EInvoiceFieldTarget.Company, "Phone");
    private static readonly EInvoiceRuleMeaning SellerEmail = M("Your company's email address is missing.", "Enter your email address in Company settings.", EInvoiceFieldTarget.Company, "Email");
    private static readonly EInvoiceRuleMeaning SellerVat = M("Your VAT number is missing.", "Add your VAT registration and its number in Sales tax settings.", EInvoiceFieldTarget.Settings, "SalesTaxRegistrations");
    private static readonly EInvoiceRuleMeaning SellerAddress = M("Your e-invoice address is missing.", "Enter your e-invoice address in Company settings under e-invoicing.", EInvoiceFieldTarget.Company, "ElectronicAddress");
    private static readonly EInvoiceRuleMeaning SellerSubdivision = M("Your company address needs its county or region code.", "Choose your county in Company settings under e-invoicing.", EInvoiceFieldTarget.Company, "Subdivision");

    private static readonly EInvoiceRuleMeaning BuyerName = M("The customer has no name.", "Enter the customer's name.", EInvoiceFieldTarget.Customer, "Name");
    private static readonly EInvoiceRuleMeaning BuyerCountry = M("The customer's address has no country.", "Choose the customer's country.", EInvoiceFieldTarget.Customer, "Address");
    private static readonly EInvoiceRuleMeaning BuyerAddressPart = M("The customer's address is missing its street, city or postal code.", "Complete the customer's address.", EInvoiceFieldTarget.Customer, "Address");
    private static readonly EInvoiceRuleMeaning BuyerVat = M("The customer's VAT number is missing.", "Enter the customer's VAT number.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning BuyerAddress = M("The customer's e-invoice address is missing.", "Enter the customer's e-invoice address in their e-invoicing details.", EInvoiceFieldTarget.Customer, "ElectronicAddress");
    private static readonly EInvoiceRuleMeaning BuyerReference = M("The customer's reference is missing. German public buyers give a Leitweg-ID for it.", "Enter the buyer reference in the customer's e-invoicing details or on the invoice.", EInvoiceFieldTarget.Customer, "BuyerReference");
    private static readonly EInvoiceRuleMeaning Delivery = M("The delivery address is incomplete.", "Complete the customer's address, which Argo uses as the delivery address.", EInvoiceFieldTarget.Customer, "Address");

    private static readonly EInvoiceRuleMeaning BothVat = M("A reverse charge or intra-EU sale needs your VAT number and the customer's.", "Enter the customer's VAT number, and check yours is in Sales tax settings.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning OutOfScopeVat = M("A sale that is not subject to VAT can't show a VAT number for you or the customer.", "Choose a tax code that matches your VAT registration for these lines.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning OutOfScopeMix = M("An invoice for a sale that is not subject to VAT can't hold lines taxed any other way.", "Put the lines that are not subject to VAT on an invoice of their own.", EInvoiceFieldTarget.Invoice, "LineItems");
    private static readonly EInvoiceRuleMeaning CategoryRate = M("The tax code's rate doesn't fit its e-invoice tax category.", "Open the tax code and check its e-invoice category and rate.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning Category = M("A line's tax has no e-invoice tax category.", "Give the line a tax code, or set the tax code's e-invoice category.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning ExemptionMissing = M("The tax code doesn't say why no VAT is charged.", "Open the tax code and fill in the exemption reason and its VATEX code.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning ExemptionNotAllowed = M("A taxed sale can't carry an exemption reason.", "Open the tax code and clear its exemption reason.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning Vatex = M("The tax code's VATEX code doesn't match its tax category.", "Open the tax code and choose the VATEX code that goes with its category.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning SplitPayment = M("Split payment applies only to sales between Italian businesses.", "Use a different tax code for this sale.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning IntraCommunity = M("An intra-EU supply needs the date of delivery and the country delivered to.", "Enter the supply date on the invoice and the customer's country.", EInvoiceFieldTarget.Invoice, "SupplyDate");

    private static readonly EInvoiceRuleMeaning Number = M("The invoice number can't be used in an e-invoice.", "Give the invoice a number with at least one digit and no spaces.", EInvoiceFieldTarget.Invoice, "InvoiceNumber");
    private static readonly EInvoiceRuleMeaning IssueDate = M("The invoice date can't be used in an e-invoice.", "Check the invoice date.", EInvoiceFieldTarget.Invoice, "IssueDate");
    private static readonly EInvoiceRuleMeaning DueDate = M("The invoice has no due date.", "Enter a due date on the invoice.", EInvoiceFieldTarget.Invoice, "DueDate");
    private static readonly EInvoiceRuleMeaning TypeCode = M("This kind of document can't be sent under this e-invoice format.", "Choose a different document type for the invoice.", EInvoiceFieldTarget.Invoice, "TypeCode");
    private static readonly EInvoiceRuleMeaning Currency = M("The invoice currency isn't a valid ISO currency code.", "Choose the invoice currency again.", EInvoiceFieldTarget.Invoice, "OriginalCurrency");
    private static readonly EInvoiceRuleMeaning TaxCurrency = M("The VAT in your own currency is missing or doesn't fit.", "Fetch the exchange rate for the invoice date, then try again.", EInvoiceFieldTarget.Invoice, "OriginalCurrency");
    private static readonly EInvoiceRuleMeaning NoLines = M("The invoice has no lines.", "Add at least one line to the invoice.", EInvoiceFieldTarget.Invoice, "LineItems");
    private static readonly EInvoiceRuleMeaning LineName = M("A line has no description.", "Enter a description for the line.", EInvoiceFieldTarget.Line, "Description");
    private static readonly EInvoiceRuleMeaning LinePrice = M("A line's price is below zero.", "Enter the price as a positive amount. To take money off, add a discount or issue a credit note.", EInvoiceFieldTarget.Line, "UnitPrice");
    private static readonly EInvoiceRuleMeaning Unit = M("A line's unit has no UN/ECE unit code.", "Choose one of the listed units for the line or its product.", EInvoiceFieldTarget.Line, "Unit");
    private static readonly EInvoiceRuleMeaning Notes = M("The invoice has more notes than this format allows.", "Shorten the invoice's notes.", EInvoiceFieldTarget.Invoice, "Notes");
    private static readonly EInvoiceRuleMeaning Preceding = M("The invoice it corrects is missing or has no date.", "Choose the original invoice this one corrects.", EInvoiceFieldTarget.Invoice, "PrecedingInvoiceId");
    private static readonly EInvoiceRuleMeaning Payment = M("The invoice doesn't say how to pay it.", "Enter your IBAN in Company settings under e-invoicing.", EInvoiceFieldTarget.Company, "Iban");
    private static readonly EInvoiceRuleMeaning PaymentMeans = M("The payment method needs details the invoice doesn't have.", "Choose a different payment method on the invoice, or enter the details it needs.", EInvoiceFieldTarget.Invoice, "PaymentMeansCode");
    private static readonly EInvoiceRuleMeaning Reason = M("A discount, fee or charge has no reason, or its reason code isn't valid.", "Give the fee a label on the invoice.", EInvoiceFieldTarget.Invoice, "CustomFeeLabel");
    private static readonly EInvoiceRuleMeaning Period = M("A billing period ends before it starts or falls outside the invoice's period.", "Check the dates of the billing period.", EInvoiceFieldTarget.Invoice, "SupplyDate");
    private static readonly EInvoiceRuleMeaning Attachment = M("An attached file can't be sent with the e-invoice.", "Attach the file as a PDF, PNG, JPEG, CSV or spreadsheet, under a name no other attachment uses.");
    private static readonly EInvoiceRuleMeaning Scheme = M("An identifier is missing the code that says what kind of number it is.", "Check the e-invoice address and its type in the e-invoicing details.", EInvoiceFieldTarget.Customer, "ElectronicAddressScheme");
    private static readonly EInvoiceRuleMeaning CountryCode = M("A country isn't a valid ISO country code.", "Choose the country again in the address.", EInvoiceFieldTarget.Customer, "Address");
    private static readonly EInvoiceRuleMeaning VatPrefix = M("A VAT number doesn't start with its country's two letters.", "Enter the VAT number with its country prefix, such as DE123456789.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning Representative = M("The tax representative or payee details are incomplete.", "Complete the tax representative's or payee's name and address.");
    private static readonly EInvoiceRuleMeaning TooLong = M("A detail is longer than the tax authority allows.", "Shorten the text the rule names.");
    private static readonly EInvoiceRuleMeaning RoBuyerId = M("The customer's tax code (CUI) or VAT number is missing.", "Enter the customer's tax code as their tax number.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning RoSector = M("An address in Bucharest must give its sector as the city, such as Sector 1.", "Enter the sector as the city in the address.", EInvoiceFieldTarget.Customer, "Address");
    private static readonly EInvoiceRuleMeaning HrOperator = M("The operator who issues the invoice is missing, or their OIB isn't valid.", "Enter the operator's OIB and mark in the Croatian e-invoicing settings.", EInvoiceFieldTarget.Settings, "OperatorOib");
    private static readonly EInvoiceRuleMeaning HrOib = M("A Croatian VAT number isn't a valid OIB.", "Enter the 11-digit OIB with its HR prefix.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning HrBuyerVat = M("Croatian e-invoices need the customer's VAT number or OIB.", "Enter the customer's OIB as their tax number.", EInvoiceFieldTarget.Customer, "TaxNumber");
    private static readonly EInvoiceRuleMeaning HrKpd = M("A line has no KPD product classification code.", "Choose the KPD code for the line's product.", EInvoiceFieldTarget.Product, "Classification");
    private static readonly EInvoiceRuleMeaning HrCategoryName = M("A line that is exempt or not subject to VAT needs its Croatian tax category.", "Open the tax code and choose its Croatian category.", EInvoiceFieldTarget.TaxCode, "EInvoice");
    private static readonly EInvoiceRuleMeaning HrTime = M("The invoice has no time of issue.", "Save the invoice again so Argo records when it was issued.", EInvoiceFieldTarget.Invoice, "IssueTime");
    private static readonly EInvoiceRuleMeaning HrProcess = M("The invoice has no Croatian process type, such as P1.", "Choose the process type in the invoice's e-invoicing details.", EInvoiceFieldTarget.Invoice, "ProcessType");
    private static readonly EInvoiceRuleMeaning FlatTax = M("The invoice's tax is a flat amount, which an e-invoice can't carry. E-invoices need a rate for every line.", "Give each line a tax code, or change the invoice's tax to a rate.", EInvoiceFieldTarget.Invoice, "TaxRate");
    private static readonly EInvoiceRuleMeaning CustomerMissing = M("The invoice has no customer.", "Choose the customer on the invoice.", EInvoiceFieldTarget.Invoice, "CustomerId");
    private static readonly EInvoiceRuleMeaning RateMissing = M("The exchange rate to your own currency for the invoice date hasn't been fetched yet.", "Connect to the internet so Argo can fetch the rate, then try again.", EInvoiceFieldTarget.Invoice, "OriginalCurrency");

    private static readonly Dictionary<string, EInvoiceRuleMeaning> ByCode = Build();

    public static EInvoiceRuleMeaning For(string code)
    {
        if (ByCode.TryGetValue(code, out var meaning))
            return meaning;
        if (code.StartsWith("BR-DEC-", StringComparison.Ordinal) || code.StartsWith("BR-CO-1", StringComparison.Ordinal))
            return Amounts;
        return code.StartsWith("BR-RO-L", StringComparison.Ordinal) ? TooLong : General;
    }

    private static Dictionary<string, EInvoiceRuleMeaning> Build()
    {
        var map = new Dictionary<string, EInvoiceRuleMeaning>(StringComparer.Ordinal);
        void Add(EInvoiceRuleMeaning meaning, params string[] codes)
        {
            foreach (var code in codes)
                map[code] = meaning;
        }

        Add(FileShape, "BR-01", "BR-12", "BR-13", "BR-14", "BR-15", "BR-21", "BR-22", "BR-24", "BR-26", "BR-45", "BR-46", "BR-47", "BR-48", "BR-CO-18",
            "PEPPOL-EN16931-R001", "PEPPOL-EN16931-R004", "PEPPOL-EN16931-R007", "PEPPOL-EN16931-R008", "PEPPOL-EN16931-R043", "PEPPOL-EN16931-R053",
            "PEPPOL-EN16931-R054", "PEPPOL-EN16931-R080", "PEPPOL-EN16931-R100", "PEPPOL-EN16931-R101", "PEPPOL-EN16931-F001", "BR-RO-001", "HR-BR-5", "HR-BR-33",
            "BR-CO-03", "BR-CL-03", "BR-CL-06", "BR-CL-07", "BR-CL-08", "BR-RO-040", "PEPPOL-EN16931-CL006", "PEPPOL-EN16931-R051");
        Add(Amounts, "BR-CO-10", "BR-CO-11", "BR-CO-12", "BR-CO-13", "BR-CO-14", "BR-CO-15", "BR-CO-16", "BR-CO-17", "BR-S-08", "BR-S-09", "BR-Z-08", "BR-Z-09",
            "BR-E-08", "BR-E-09", "BR-AE-08", "BR-AE-09", "BR-IC-08", "BR-IC-09", "BR-G-08", "BR-G-09", "BR-O-08", "BR-O-09", "BR-IG-08", "BR-IG-09", "BR-IP-08",
            "BR-IP-09", "PEPPOL-EN16931-R040", "PEPPOL-EN16931-R041", "PEPPOL-EN16931-R042", "PEPPOL-EN16931-R044", "PEPPOL-EN16931-R046", "PEPPOL-EN16931-R055",
            "PEPPOL-EN16931-R120", "PEPPOL-EN16931-R121", "PEPPOL-EN16931-R130", "BR-RO-Z2", "HR-BR-20", "HR-BR-21", "HR-BR-26", "HR-BR-27", "HR-BR-28", "HR-BR-29",
            "HR-BR-30", "HR-BR-32", "HR-BR-54", "HR-BR-55", "HR-BR-56", "BR-27", "BR-28");
        Add(SellerName, "BR-06");
        Add(BuyerName, "BR-07", "GR-R-005");
        Add(SellerCountry, "BR-08", "BR-09");
        Add(BuyerCountry, "BR-10", "BR-11");
        Add(SellerStreet, "IT-R-002");
        Add(SellerCity, "BR-DE-3", "DE-R-003", "IT-R-003");
        Add(SellerPostCode, "BR-DE-4", "DE-R-004", "IT-R-004");
        Add(SellerContact, "BR-DE-2", "BR-DE-5", "BR-DE-6", "DE-R-002", "DE-R-005", "DE-R-006");
        Add(SellerEmail, "BR-DE-7", "DE-R-007");
        Add(SellerVat, "BR-S-02", "BR-S-03", "BR-S-04", "BR-Z-02", "BR-Z-03", "BR-Z-04", "BR-E-02", "BR-E-03", "BR-E-04", "BR-G-02", "BR-G-03", "BR-G-04",
            "BR-IG-02", "BR-IG-03", "BR-IG-04", "BR-IP-02", "BR-IP-03", "BR-IP-04", "BR-CO-26", "BR-DE-16", "DE-R-016", "BR-RO-065", "IT-R-001");
        Add(SellerAddress, "BR-62", "PEPPOL-EN16931-R020", "HR-BR-7");
        Add(SellerSubdivision, "BR-RO-110");
        Add(BuyerAddressPart, "BR-DE-8", "BR-DE-9", "DE-R-008", "DE-R-009", "BR-RO-080", "BR-RO-090");
        Add(BuyerAddress, "BR-63", "PEPPOL-EN16931-R010", "HR-BR-10");
        Add(BuyerReference, "BR-DE-15", "DE-R-015", "PEPPOL-EN16931-R003");
        Add(Delivery, "BR-57", "BR-DE-10", "BR-DE-11", "DE-R-010", "DE-R-011", "BR-RO-180", "BR-RO-200", "BR-RO-210");
        Add(BothVat, "BR-AE-02", "BR-AE-03", "BR-AE-04", "BR-IC-02", "BR-IC-03", "BR-IC-04");
        Add(OutOfScopeVat, "BR-O-02", "BR-O-03", "BR-O-04");
        Add(OutOfScopeMix, "BR-O-11", "BR-O-12", "BR-O-13", "BR-O-14");
        Add(CategoryRate, "BR-S-05", "BR-S-06", "BR-S-07", "BR-Z-05", "BR-Z-06", "BR-Z-07", "BR-E-05", "BR-E-06", "BR-E-07", "BR-AE-05", "BR-AE-06", "BR-AE-07",
            "BR-IC-05", "BR-IC-06", "BR-IC-07", "BR-G-05", "BR-G-06", "BR-G-07", "BR-O-05", "BR-O-06", "BR-O-07", "BR-IG-05", "BR-IG-06", "BR-IG-07", "BR-IP-05",
            "BR-IP-06", "BR-IP-07", "HR-BR-S-10", "HR-BR-Z-10", "HR-BR-E-10", "HR-BR-AE-10");
        Add(Category, "BR-CO-04", "BR-32", "BR-37", "BR-CL-17", "BR-CL-18", "BR-S-01", "BR-Z-01", "BR-E-01", "BR-AE-01", "BR-IC-01", "BR-G-01", "BR-O-01", "BR-IG-01", "BR-IP-01");
        Add(ExemptionMissing, "BR-E-10", "BR-AE-10", "BR-IC-10", "BR-G-10", "BR-O-10", "HR-BR-36", "HR-BR-13");
        Add(ExemptionNotAllowed, "BR-S-10", "BR-Z-10", "BR-IG-10", "BR-IP-10");
        Add(Vatex, "BR-CL-22", "PEPPOL-EN16931-P0104", "PEPPOL-EN16931-P0105", "PEPPOL-EN16931-P0106", "PEPPOL-EN16931-P0107", "PEPPOL-EN16931-P0108",
            "PEPPOL-EN16931-P0109", "PEPPOL-EN16931-P0110", "PEPPOL-EN16931-P0111");
        Add(SplitPayment, "BR-B-01", "BR-B-02");
        Add(IntraCommunity, "BR-IC-11", "BR-IC-12");
        Add(Number, "BR-02", "HR-BR-1", "BR-RO-010");
        Add(IssueDate, "BR-03", "HR-BR-40");
        Add(DueDate, "HR-BR-4", "HR-BR-41");
        Add(TypeCode, "BR-04", "BR-CL-01", "PEPPOL-EN16931-P0100", "PEPPOL-EN16931-P0101", "PEPPOL-EN16931-P0112", "BR-RO-020");
        Add(Currency, "BR-05", "BR-CL-04", "PEPPOL-EN16931-CL007");
        Add(TaxCurrency, "BR-53", "BR-CL-05", "PEPPOL-EN16931-R005", "BR-RO-030");
        Add(NoLines, "BR-16");
        Add(LineName, "BR-25", "HR-BR-46", "HR-BR-47");
        Add(Unit, "BR-23", "BR-CL-23");
        Add(Notes, "PEPPOL-EN16931-R002", "BR-RO-A020");
        Add(Preceding, "BR-55", "HR-BR-6", "HR-BR-45", "BR-RO-A500");
        Add(Payment, "BR-49", "BR-50", "BR-61", "BR-DE-1", "BR-DE-23-a", "DE-R-001", "DE-R-023-1");
        Add(PaymentMeans, "BR-CL-16", "BR-DE-23-b", "BR-DE-24-a", "BR-DE-24-b", "BR-DE-25-a", "BR-DE-25-b", "BR-DE-30", "BR-DE-31", "DE-R-023-2",
            "DE-R-024-1", "DE-R-024-2", "DE-R-025-1", "DE-R-025-2", "DE-R-030", "DE-R-031", "PEPPOL-EN16931-R061", "BR-DE-18", "DE-R-018");
        Add(Reason, "BR-33", "BR-38", "BR-42", "BR-44", "BR-CO-05", "BR-CO-06", "BR-CO-07", "BR-CO-08", "BR-CO-21", "BR-CO-22", "BR-CO-23", "BR-CO-24",
            "BR-CL-19", "BR-CL-20", "PEPPOL-EN16931-CL002", "PEPPOL-EN16931-CL003", "BR-31", "BR-36", "BR-41", "BR-43");
        Add(Period, "BR-29", "BR-30", "BR-CO-19", "BR-CO-20", "PEPPOL-EN16931-R110", "PEPPOL-EN16931-R111", "HR-BR-44", "HR-BR-48", "HR-BR-49", "HR-BR-50",
            "HR-BR-51", "HR-BR-52");
        Add(Attachment, "BR-52", "BR-CL-24", "PEPPOL-EN16931-CL001", "BR-DE-22", "DE-R-022", "BR-RO-A050", "BR-RO-230", "BR-54");
        Add(Scheme, "BR-64", "BR-65", "BR-CL-10", "BR-CL-11", "BR-CL-13", "BR-CL-21", "BR-CL-25", "BR-CL-26", "PEPPOL-EN16931-CL008");
        Add(CountryCode, "BR-CL-14", "BR-CL-15");
        Add(VatPrefix, "BR-CO-09");
        Add(Representative, "BR-17", "BR-18", "BR-19", "BR-20", "BR-56", "BR-RO-140", "BR-RO-150", "BR-RO-160", "BR-RO-170");
        Add(RoBuyerId, "BR-RO-120");
        Add(RoSector, "BR-RO-100");
        Add(HrOperator, "HR-BR-9", "HR-BR-37");
        Add(HrOib, "HR-BR-53");
        Add(HrBuyerVat, "HR-BR-S-1", "HR-BR-S-2", "HR-BR-S-3", "HR-BR-Z-1", "HR-BR-Z-2", "HR-BR-Z-3", "HR-BR-E-1", "HR-BR-E-2", "HR-BR-E-3", "HR-BR-AE-1",
            "HR-BR-AE-2", "HR-BR-AE-3");
        Add(HrKpd, "HR-BR-25");
        Add(HrCategoryName, "HR-BR-16", "HR-BR-11");
        Add(HrTime, "HR-BR-2");
        Add(HrProcess, "HR-BR-34", "HR-BR-42");
        Add(FlatTax, EInvoiceRules.FlatTax);
        Add(CustomerMissing, EInvoiceRules.CustomerMissing);
        Add(RateMissing, EInvoiceRules.RateMissing);
        return map;
    }

    /// <summary>Every English string the table holds, so translation can collect them.</summary>
    public static IEnumerable<string> AllText() => ByCode.Values.Concat([Amounts, FileShape, General, TooLong]).Distinct()
        .SelectMany(m => m.Steps.Prepend(m.Meaning));
}

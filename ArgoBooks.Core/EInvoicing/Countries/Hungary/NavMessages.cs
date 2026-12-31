using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>What NAV's error, validation and warning codes mean in plain English, and what to do about each.</summary>
public static class NavMessages
{
    /// <summary>A code's meaning, its steps and the field its fix button opens.</summary>
    public sealed record Text(string Meaning, string[] Steps, EInvoiceFieldTarget? Target = null, string? Field = null);

    // Every text is a constant because the details window translates them when it shows them, and the translation tool reads constants.
    public const string LoginMeaning = "NAV did not accept the technical user's login or password.";
    public const string LoginStep = "Open Settings, then E-invoicing, and check the technical user's login and password.";
    public const string PrimaryUserStep = "If they are right, ask your primary user to check the technical user in the Online Számla web app.";
    public const string NotRegisteredMeaning = "The tax number in Settings is not registered in Online Számla.";
    public const string TaxNumberStep = "Check the tax number in Settings.";
    public const string RegisterStep = "Your primary user registers the business in the Online Számla web app if it is not registered yet.";
    public const string WrongCustomerMeaning = "The technical user does not belong to the tax number in Settings.";
    public const string RelationMeaning = "The technical user is not allowed to act for this tax number.";
    public const string RightsStep = "Ask your primary user to check the technical user's rights in the Online Számla web app.";
    public const string ForbiddenMeaning = "The technical user does not have permission for this.";
    public const string PermissionStep = "Ask your primary user to give the technical user the permissions it needs, including permission to query invoices.";
    public const string SignatureMeaning = "NAV did not accept the signing key.";
    public const string SigningKeyStep = "Open Settings and enter the technical user's signing key (XML aláírókulcs) again.";
    public const string ExchangeKeyMeaning = "The exchange key could not open the token NAV sent.";
    public const string ExchangeKeyStep = "Open Settings and enter the technical user's exchange key (XML cserekulcs) again.";
    public const string TokenMeaning = "The session with NAV ran out before the invoice went.";
    public const string NothingStep = "Nothing to do. Argo tries again by itself.";
    public const string MaintenanceMeaning = "NAV's system is down for maintenance.";
    public const string OutageStep = "Nothing to do now. Argo sends the invoice as soon as NAV is back, within the 24 hours the law allows after an outage.";
    public const string FailedMeaning = "NAV's system could not finish the request.";
    public const string BusyMeaning = "NAV asked Argo to slow down for a moment.";
    public const string ClockMeaning = "This computer's clock is more than a day away from NAV's.";
    public const string ClockStep = "Set this computer's date and time to update automatically, then Argo tries again.";
    public const string SoftwareMeaning = "NAV could not read the request Argo sent.";
    public const string SupportStep = "Contact Argo support and include NAV's message shown here.";
    public const string AnnulmentBlockedMeaning = "NAV is not taking technical annulments right now.";
    public const string LaterStep = "Try again later.";
    public const string NumberUsedMeaning = "NAV already has an invoice with this number from your business.";
    public const string NumberUsedStep = "Check whether this invoice was already reported, for example from other software.";
    public const string NumberAccountantStep = "If another invoice used this number, talk to your accountant: each number can be reported only once.";
    public const string SellerNumberMeaning = "The seller's tax number on the invoice is not the one the technical user belongs to.";
    public const string SellerNumberStep = "Check your business's tax number in Settings, in the form 12345678-1-12.";
    public const string ReferenceMeaning = "NAV cannot find the original invoice this change refers to.";
    public const string ReferenceStep = "Check that NAV accepted the original invoice, then send the change again.";
    public const string IndexMeaning = "Another change to the same invoice already holds this place in the order of changes.";
    public const string IndexStep = "Send the earlier change first, then this one.";
    public const string MasterMeaning = "Whether NAV has the original invoice does not match what this change says.";
    public const string CustomerMeaning = "The customer's details do not match the customer's VAT status.";
    public const string CustomerStep = "Open the customer and check whether it is a business or a private person, its country and its tax number.";
    public const string ReverseChargeMeaning = "Domestic reverse charge needs a Hungarian business customer with its full tax number.";
    public const string CodeMeaning = "A tax number's county code or a country code is not valid.";
    public const string CodeStep = "Check the tax numbers and countries of your business and of the customer.";
    public const string VatMeaning = "The VAT details on a line do not fit the tax code used.";
    public const string VatStep = "Check the tax code on each line of the invoice.";
    public const string SummaryMeaning = "The totals NAV worked out differ from the ones on the invoice.";
    public const string AmountsStep = "Check the amounts, discounts and tax codes, then send again.";
    public const string LineMeaning = "A line's amounts or details do not add up for NAV.";
    public const string LineStep = "Check the line NAV points to: its quantity, price, discount and tax code.";
    public const string HeadMeaning = "Something in the invoice's main details does not fit NAV's rules.";
    public const string HeadStep = "Check the invoice's currency, exchange rate, customer and dates.";
    public const string DateMeaning = "A date on the invoice is outside what NAV allows.";
    public const string DateStep = "Check the issue date and the date of supply.";
    public const string ProductFeeMeaning = "NAV expected product fee (termékdíj) details, which Argo does not report.";
    public const string AccountantStep = "Talk to your accountant about how to report this invoice.";
    public const string DataMeaning = "NAV could not read the invoice data Argo sent.";
    public const string SupplyDateMeaning = "The change has a different date of supply from the original invoice.";
    public const string SupplyDateStep = "Check the date of supply matches the original invoice, unless the date of supply itself changed.";
    public const string DefaultMeaning = "NAV found a problem in the invoice data.";
    public const string DefaultStep = "Read NAV's message shown here, fix what it names, then send again.";
    public const string WarningMeaning = "NAV accepted the invoice with a warning, which it may follow up.";
    public const string WarningStep = "Read NAV's message shown here. If the invoice is wrong, correct it with a modification.";

    private static readonly Dictionary<string, Text> Codes = new(StringComparer.Ordinal)
    {
        ["INVALID_SECURITY_USER"] = new(LoginMeaning, [LoginStep, PrimaryUserStep], EInvoiceFieldTarget.Settings, "NavPassword"),
        ["NOT_REGISTERED_CUSTOMER"] = new(NotRegisteredMeaning, [TaxNumberStep, RegisterStep], EInvoiceFieldTarget.Company, "NationalTaxId"),
        ["INVALID_CUSTOMER"] = new(WrongCustomerMeaning, [TaxNumberStep, RightsStep], EInvoiceFieldTarget.Company, "NationalTaxId"),
        ["INVALID_USER_RELATION"] = new(RelationMeaning, [RightsStep], EInvoiceFieldTarget.Settings, "NavLogin"),
        ["FORBIDDEN"] = new(ForbiddenMeaning, [PermissionStep], EInvoiceFieldTarget.Settings, "NavLogin"),
        ["INVALID_REQUEST_SIGNATURE"] = new(SignatureMeaning, [SigningKeyStep], EInvoiceFieldTarget.Settings, "NavSigningKey"),
        ["EXCHANGE_KEY"] = new(ExchangeKeyMeaning, [ExchangeKeyStep], EInvoiceFieldTarget.Settings, "NavExchangeKey"),
        ["INVALID_EXCHANGE_TOKEN"] = new(TokenMeaning, [NothingStep]),
        ["MAINTENANCE_MODE"] = new(MaintenanceMeaning, [OutageStep]),
        ["SERVICE_UNAVAILABLE"] = new(MaintenanceMeaning, [OutageStep]),
        ["OPERATION_FAILED"] = new(FailedMeaning, [NothingStep]),
        ["TOO_MANY_REQUESTS"] = new(BusyMeaning, [NothingStep]),
        ["REQUEST_ID_NOT_UNIQUE"] = new(FailedMeaning, [NothingStep]),
        ["INVALID_TIMESTAMP"] = new(ClockMeaning, [ClockStep]),
        ["ANNULMENT_VERIFICATION_BLOCKED"] = new(AnnulmentBlockedMeaning, [LaterStep]),
        ["INVOICE_NUMBER_NOT_UNIQUE"] = new(NumberUsedMeaning, [NumberUsedStep, NumberAccountantStep], EInvoiceFieldTarget.Invoice, "InvoiceNumber"),
        ["DUPLICATE_IN_REQUEST"] = new(NumberUsedMeaning, [NumberUsedStep], EInvoiceFieldTarget.Invoice, "InvoiceNumber"),
        ["SUPPLIER_TAX_NUMBER_MISMATCH"] = new(SellerNumberMeaning, [SellerNumberStep], EInvoiceFieldTarget.Company, "NationalTaxId"),
        ["INVALID_INVOICE_REFERENCE"] = new(ReferenceMeaning, [ReferenceStep]),
        ["MODIFICATION_INDEX_NOT_UNIQUE"] = new(IndexMeaning, [IndexStep]),
        ["MODIFY_WITHOUT_MASTER_MISMATCH"] = new(MasterMeaning, [SupportStep]),
        ["INVALID_VAT_DATA"] = new(VatMeaning, [VatStep], EInvoiceFieldTarget.TaxCode),
        ["SCHEMA_VIOLATION"] = new(DataMeaning, [SupportStep]),
        ["UNINTENDED_MODIFICATION_DELIVERY_DATE"] = new(SupplyDateMeaning, [SupplyDateStep], EInvoiceFieldTarget.Invoice, "SupplyDate"),
        ["UNINTENDED_CANCELLATION_DELIVERY_DATE"] = new(SupplyDateMeaning, [SupplyDateStep], EInvoiceFieldTarget.Invoice, "SupplyDate"),
        ["INCORRECT_LINE_DATA_VAT_DOMESTIC_REVERSE_CHARGE"] = new(ReverseChargeMeaning, [CustomerStep], EInvoiceFieldTarget.Customer, "TaxNumber")
    };

    private static readonly string[] SoftwareCodes =
    [
        "INVALID_REQUEST", "INDEX_NOT_SEQUENTIAL", "INVALID_OPERATION", "REQUEST_VERSION_NOT_ALLOWED", "STATUS_QUERY_NOT_ALLOWED",
        "INVALID_PASSWORD_HASH_CRYPTO", "INVALID_REQUEST_SIGNATURE_HASH_CRYPTO", "INVALID_REQUEST_VERSION", "INVALID_HEADER_VERSION",
        "INVALID_PREDECESSOR_TAX_NUMBER", "MULTIPLE_QUERY_RESULT_FOUND", "DECOMPRESSION_ERROR", "COMPRESSION_TOLERANCE_EXCEEDED"
    ];

    /// <summary>The text for a code: its own, its family's, or the default for an error or a warning.</summary>
    public static Text For(string code, bool warning = false)
    {
        if (Codes.TryGetValue(code, out var text))
            return text;
        if (SoftwareCodes.Contains(code) || code.StartsWith("BAD_QUERY_PARAM", StringComparison.Ordinal))
            return new Text(SoftwareMeaning, [SupportStep]);
        if (code.StartsWith("CUSTOMER_", StringComparison.Ordinal) || code.StartsWith("MISSING_CUSTOMER", StringComparison.Ordinal)
            || code.StartsWith("MISSING_HEAD_DATA_CUSTOMER", StringComparison.Ordinal) || code.StartsWith("SUPPLIER_CUSTOMER", StringComparison.Ordinal))
            return new Text(CustomerMeaning, [CustomerStep], EInvoiceFieldTarget.Customer, "TaxNumber");
        if (code.StartsWith("INVOICE_REFERENCE", StringComparison.Ordinal) || code.StartsWith("INVALID_INVOICE", StringComparison.Ordinal))
            return new Text(ReferenceMeaning, [ReferenceStep]);
        if (code.StartsWith("INCORRECT_COUNTY", StringComparison.Ordinal) || code.StartsWith("INCORRECT_COUNTRY", StringComparison.Ordinal))
            return new Text(CodeMeaning, [CodeStep]);
        if (code.StartsWith("INCORRECT_VAT", StringComparison.Ordinal) || code.StartsWith("VAT_AMOUNT_MISMATCH", StringComparison.Ordinal))
            return new Text(VatMeaning, [VatStep], EInvoiceFieldTarget.TaxCode);
        if (code.StartsWith("INCORRECT_PRODUCT", StringComparison.Ordinal) || code.StartsWith("MISSING_PRODUCT", StringComparison.Ordinal)
            || code.StartsWith("MISSING_LINE_PRODUCT", StringComparison.Ordinal))
            return new Text(ProductFeeMeaning, [AccountantStep]);
        if (code.StartsWith("INCORRECT_SUMMARY", StringComparison.Ordinal) || code.StartsWith("INVALID_SUMMARY", StringComparison.Ordinal)
            || code.StartsWith("LINE_SUMMARY", StringComparison.Ordinal))
            return new Text(SummaryMeaning, [AmountsStep, SupportStep]);
        if (code.StartsWith("INCORRECT_LINE", StringComparison.Ordinal) || code.StartsWith("INVALID_LINE", StringComparison.Ordinal)
            || code.StartsWith("MISSING_LINE", StringComparison.Ordinal) || code.StartsWith("LINE_", StringComparison.Ordinal)
            || code.StartsWith("MANDATORY_LINE", StringComparison.Ordinal) || code.StartsWith("INVOICE_LINE", StringComparison.Ordinal))
            return new Text(LineMeaning, [LineStep], EInvoiceFieldTarget.Line);
        if (code.StartsWith("INCORRECT_DATE", StringComparison.Ordinal) || code.StartsWith("ISSUE_DATE", StringComparison.Ordinal))
            return new Text(DateMeaning, [DateStep], EInvoiceFieldTarget.Invoice, "IssueDate");
        if (code.StartsWith("INCORRECT_HEAD", StringComparison.Ordinal) || code.StartsWith("MISSING_HEAD", StringComparison.Ordinal))
            return new Text(HeadMeaning, [HeadStep], EInvoiceFieldTarget.Invoice);
        return warning ? new Text(WarningMeaning, [WarningStep]) : new Text(DefaultMeaning, [DefaultStep]);
    }

    /// <summary>A problem for one of NAV's codes, keeping NAV's own words as they came.</summary>
    public static EInvoiceProblem Problem(string code, string? systemText, bool warning = false, int? line = null)
    {
        var text = warning && !Codes.ContainsKey(code) ? new Text(WarningMeaning, [WarningStep]) : For(code, warning);
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = "NAV " + code,
            SystemText = string.IsNullOrWhiteSpace(systemText) ? null : systemText.Trim(),
            Meaning = text.Meaning,
            WhatToDo = [.. text.Steps],
            Field = text.Target is { } target
                ? new EInvoiceFieldRef { Target = target, Name = text.Field ?? string.Empty, LineIndex = target == EInvoiceFieldTarget.Line && line is > 0 ? line - 1 : null }
                : null
        };
    }
}

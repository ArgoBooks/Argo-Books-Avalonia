using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.Services.Pakistan;

/// <summary>FBR's sales error codes (DI API v1.12, section 7) in plain words: what each means for the business, what to change, and where.</summary>
public static class FbrErrors
{
    /// <summary>A refusal as a problem with FBR's own code and words, what they mean and the field that fixes it.</summary>
    public static EInvoiceProblem Problem(string? code, string? fbrText, int? line = null)
    {
        var known = code is { Length: > 0 } && Meaning(code) != null;
        var (target, field) = known ? FieldOf(code!) : (EInvoiceFieldTarget.Invoice, string.Empty);
        return new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = code is { Length: > 0 } ? code : "FBR",
            SystemText = string.IsNullOrWhiteSpace(fbrText) ? null : fbrText.Trim(),
            Meaning = known ? Meaning(code!)! : Unknown,
            WhatToDo = known ? [.. Steps(code!)] : [UnknownStep],
            Field = new EInvoiceFieldRef
            {
                Target = target, Name = field,
                LineIndex = target is EInvoiceFieldTarget.Line or EInvoiceFieldTarget.Product ? line : null
            }
        };
    }

    /// <summary>Whether FBR's table lists the code.</summary>
    public static bool IsKnown(string? code) => code != null && Meaning(code) != null;

    /// <summary>What the code means for the business, or null for a code FBR's table doesn't list.</summary>
    public static string? Meaning(string code) => code switch
    {
        "0001" => "FBR has no sales tax registration for your NTN.",
        "0002" => "The buyer's NTN or CNIC isn't in the shape FBR takes.",
        "0003" => "FBR didn't recognise the document type sent.",
        "0005" => "FBR couldn't read the invoice date.",
        "0006" => "FBR can't find the sale invoice this withholding refers to.",
        "0007" => "The sale type doesn't go with your registration.",
        "0008" => "The sales tax the buyer withholds must be nil or the whole sales tax on the invoice.",
        "0009" => "A registered buyer needs their NTN or CNIC on the invoice.",
        "0010" => "The buyer's name is missing.",
        "0011" => "The document type is missing.",
        "0012" => "The buyer's registration type is missing.",
        "0013" => "The sale type is missing or isn't one FBR lists.",
        "0018" => "A line has no sales tax amount.",
        "0019" => "A line has no HS code.",
        "0020" => "A line has no tax rate.",
        "0021" => "A line has no value or quantity.",
        "0022" => "A line has no amount for the tax withheld at source.",
        "0023" => "A line has no sales tax amount.",
        "0024" => "A line has no amount for the sales tax withheld.",
        "0026" => "A debit note must give the FBR number of the invoice it corrects.",
        "0027" => "FBR asks for the reason for the debit note.",
        "0028" => "A debit note with the reason Others needs remarks.",
        "0029" => "A debit note can't be dated before the invoice it corrects.",
        "0030" => "FBR doesn't take an unregistered distributor on this date.",
        "0031" => "A line has no sales tax amount.",
        "0032" => "Only government bodies and FTN holders can post a withholding invoice.",
        "0034" => "FBR takes a debit note only within 180 days of the invoice it corrects.",
        "0035" => "The note can't be dated before the invoice it corrects.",
        "0036" => "The note takes off more value than the invoice had.",
        "0037" => "The note takes off more withheld tax than the invoice had.",
        "0039" => "The withholding doesn't match the sale invoice it refers to.",
        "0041" => "The invoice number is missing.",
        "0042" => "The invoice date is missing.",
        "0043" => "The invoice date isn't a real date.",
        "0044" => "A line has no HS code.",
        "0046" => "A line has no tax rate, or the rate doesn't go with the sale type.",
        "0050" => "For cotton ginners, the tax withheld must be nil or the whole sales tax.",
        "0052" => "FBR doesn't take this HS code with the sale type chosen.",
        "0053" => "The buyer's registration type isn't one FBR takes.",
        "0055" => "The tax withheld as a withholding agent is missing or not a number.",
        "0056" => "The buyer isn't registered in the steel sector.",
        "0057" => "FBR can't find the invoice this note points to.",
        "0058" => "The buyer's number is your own, and FBR doesn't take an invoice to yourself.",
        "0064" => "FBR already holds a note against this invoice.",
        "0067" => "A debit note can't take off more sales tax than the invoice charged.",
        "0068" => "The note's sales tax is less than its rate gives.",
        "0070" => "A withholding invoice can't go to an unregistered buyer.",
        "0071" => "FBR allows this kind of note only for some businesses.",
        "0073" => "The province you supply from is missing.",
        "0074" => "The province the goods go to is missing.",
        "0077" => "This sale type needs the schedule or S.R.O. number.",
        "0078" => "This sale type needs the item's serial number in the schedule or S.R.O.",
        "0079" => "This rate isn't allowed on a line worth more than FBR's limit for it.",
        "0080" => "A line has no further tax amount.",
        "0081" => "A line has no amount for input credit not allowed.",
        "0082" => "FBR has no sales tax registration for your NTN.",
        "0083" => "The seller's NTN doesn't match the token.",
        "0085" => "A line has no total value of sales.",
        "0086" => "This sale type is only for EFS licence holders who imported compressor scrap.",
        "0087" => "FBR's petroleum levy rates aren't set up for this sale.",
        "0088" => "The invoice number may hold only letters, digits and hyphens between them.",
        "0089" => "A line has no federal excise duty amount.",
        "0090" => "Third Schedule goods need their retail price on the line.",
        "0091" => "Extra tax must be left empty for this sale.",
        "0092" => "The sale type is missing or isn't one FBR lists.",
        "0093" => "A manufacturer can't use this sale type.",
        "0095" => "A line has no extra tax amount.",
        "0096" => "FBR takes only KWH as the unit for this HS code.",
        "0097" => "FBR takes only KG as the unit for this HS code.",
        "0098" => "A line has no quantity.",
        "0099" => "The unit doesn't match the one FBR expects for this HS code.",
        "0100" => "The cotton ginners sale type is only for registered buyers.",
        "0101" => "Steel sector sales use the toll manufacturing sale type.",
        "0102" => "The sales tax on Third Schedule goods must be worked out on their retail price.",
        "0103" => "The sales tax on potassium chlorate isn't worked out as FBR does it.",
        "0104" => "A line's sales tax doesn't match its rate.",
        "0105" => "A line's sales tax doesn't match its quantity.",
        "0106" => "The invoice says the buyer is registered, but FBR has no sales tax registration for their NTN.",
        "0107" => "The buyer's NTN or CNIC doesn't match FBR's records.",
        "0108" => "Your NTN isn't one FBR recognises.",
        "0109" => "The document type doesn't go with this invoice.",
        "0111" => "The purchase type doesn't go with this invoice.",
        "0113" => "FBR couldn't read a date on the invoice.",
        "0300" => "A line has an amount FBR can't read as a number.",
        "0401" => "FBR didn't accept the token for your NTN.",
        "0402" => "FBR didn't accept the token for the buyer's NTN or CNIC.",
        _ => null
    };

    /// <summary>What to change before posting again.</summary>
    public static IReadOnlyList<string> Steps(string code) => code switch
    {
        "0106" => [BuyerRegisteredStep, BuyerUnregisteredStep],
        "0008" or "0050" => [WithheldStep],
        _ => [Step(code)]
    };

    private static string Step(string code) => code switch
    {
        "0001" or "0082" or "0083" or "0108" or "0401" => TokenStep,
        "0002" or "0009" or "0107" or "0402" => BuyerNumberStep,
        "0053" or "0012" or "0100" or "0070" => BuyerTypeStep,
        "0010" => "Open the customer and give their name as their registration shows it.",
        "0074" => "Open the customer and choose the province the goods go to.",
        "0073" => "In Settings, E-invoicing, choose the province you are registered in.",
        "0058" => "Check the customer's NTN: it is yours.",
        "0005" or "0042" or "0043" or "0113" or "0029" or "0035" => "Check the date, then post again.",
        "0026" or "0057" => "Post the original invoice to FBR first, then the note.",
        "0034" => "Ask your Commissioner Inland Revenue to extend the time, as rule 22(4) allows, before posting the note.",
        "0036" or "0037" or "0067" => "Lower the quantities or prices on the note so it stays within the invoice.",
        "0064" => "Check the note in IRIS. If it is already there, nothing more needs posting.",
        "0027" or "0028" => "Choose the reason on the note, and give remarks when the reason is Others.",
        "0022" or "0024" or "0055" => WithheldStep,
        "0007" or "0013" or "0092" or "0093" or "0101" or "0030" or "0032" or "0086" or "0087" or "0071" => SaleTypeStep,
        "0019" or "0044" or "0052" => "Check the product's HS code against the customs tariff, or pick the sale type the goods fall under.",
        "0096" or "0097" or "0099" => "Choose the unit FBR lists for the HS code on the product, then post again.",
        "0020" or "0046" or "0079" or "0104" or "0105" or "0068" => "Check the sale type and, for a reduced rate, the rate on the invoice.",
        "0077" or "0078" => "Give the schedule or S.R.O. and the item's serial number on the invoice.",
        "0090" or "0102" => "Give each product its printed retail price, then post again.",
        "0088" or "0041" => "In Settings, E-invoicing, use a number series of letters, digits and hyphens, such as STI-{YYYY}-{0000}.",
        _ => ArgoFillsStep
    };

    private static (EInvoiceFieldTarget Target, string Field) FieldOf(string code) => code switch
    {
        "0001" or "0082" or "0083" or "0108" or "0401" => (EInvoiceFieldTarget.Settings, "Token"),
        "0073" => (EInvoiceFieldTarget.Settings, "Province"),
        "0088" or "0041" => (EInvoiceFieldTarget.Settings, "Numbering"),
        "0002" or "0009" or "0107" or "0402" or "0058" => (EInvoiceFieldTarget.Customer, "TaxNumber"),
        "0053" or "0012" or "0100" or "0070" or "0106" => (EInvoiceFieldTarget.Customer, "BuyerType"),
        "0010" => (EInvoiceFieldTarget.Customer, "Name"),
        "0074" => (EInvoiceFieldTarget.Customer, "Province"),
        "0019" or "0044" or "0052" => (EInvoiceFieldTarget.Product, "HsCode"),
        "0096" or "0097" or "0099" => (EInvoiceFieldTarget.Product, "FbrUnit"),
        "0090" or "0102" => (EInvoiceFieldTarget.Product, "RetailPrice"),
        "0036" or "0067" or "0068" or "0098" or "0021" => (EInvoiceFieldTarget.Line, "Quantity"),
        "0008" or "0050" or "0022" or "0024" or "0055" or "0037" => (EInvoiceFieldTarget.Invoice, "Withheld"),
        "0005" or "0042" or "0043" or "0113" or "0029" or "0035" or "0034" => (EInvoiceFieldTarget.Invoice, "IssueDate"),
        "0026" or "0057" or "0064" => (EInvoiceFieldTarget.Invoice, "Reference"),
        "0027" or "0028" => (EInvoiceFieldTarget.Invoice, "Reason"),
        "0077" or "0078" => (EInvoiceFieldTarget.Invoice, "SroSchedule"),
        "0020" or "0046" or "0079" or "0104" or "0105" => (EInvoiceFieldTarget.Invoice, "Rate"),
        _ => (EInvoiceFieldTarget.Invoice, "SaleType")
    };

    // The problem texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string TokenStep = "Check the NTN in Settings, E-invoicing, and that the token pasted there is the one IRIS shows for it.";
    public const string BuyerNumberStep = "Open the customer and type the NTN as 7 digits, or the CNIC as 13 digits with no dashes.";
    public const string BuyerTypeStep = "Open the customer and check whether they are registered for sales tax, with Check with FBR.";
    public const string BuyerRegisteredStep = "If the NTN was typed wrong, correct it on the customer and post again.";
    public const string BuyerUnregisteredStep = "If they aren't registered, mark them Unregistered. The invoice then adds 4% further tax, so check the total with them before you post it again.";
    public const string WithheldStep = "Set what the buyer withholds to nil or to the full sales tax, then post again.";
    public const string SaleTypeStep = "Pick the sale type IRIS lists for your business and these goods.";
    public const string ArgoFillsStep = "Argo fills this in itself, so post again. If FBR refuses it again, send the JSON file from FBR details to PRAL through the DI CRM.";
    public const string Unknown = "FBR refused the invoice with a code its published table doesn't list.";
    public const string UnknownStep = "Read FBR's words above, change what they name, and post again. PRAL's DI CRM can explain the code.";
}

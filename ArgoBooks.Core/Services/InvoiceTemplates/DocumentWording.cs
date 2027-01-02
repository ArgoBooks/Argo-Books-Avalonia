using System.Globalization;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

/// <summary>
/// The language a document prints in: the words the shared templates put around its figures, and how
/// its amounts, dates and percents are written. Every default is the English the templates always
/// printed, so a document rendered with <see cref="English"/> is unchanged to the byte.
/// </summary>
public sealed record DocumentWording
{
    /// <summary>The English wording, and the renderer's default.</summary>
    public static readonly DocumentWording English = new();

    /// <summary>The page's language code, for the html element.</summary>
    public string Language { get; init; } = "en";

    public string BillTo { get; init; } = "Bill To";
    public string SoldTo { get; init; } = "Sold To";
    public string IssueDate { get; init; } = "Issue Date";
    public string Date { get; init; } = "Date";
    public string Issued { get; init; } = "Issued";
    public string Due { get; init; } = "Due";
    public string ReceiptDate { get; init; } = "Receipt Date";
    public string Overdue { get; init; } = "Overdue";
    public string Description { get; init; } = "Description";
    public string Quantity { get; init; } = "Qty";
    public string Price { get; init; } = "Price";
    public string Rate { get; init; } = "Rate";
    public string UnitPrice { get; init; } = "Unit Price";
    public string Amount { get; init; } = "Amount";
    public string Subtotal { get; init; } = "Subtotal";
    public string Shipping { get; init; } = "Shipping";
    public string SecurityDeposit { get; init; } = "Security Deposit";
    public string Discount { get; init; } = "Discount";
    public string AmountPaid { get; init; } = "Amount Paid";
    public string Paid { get; init; } = "Paid";
    public string Credit { get; init; } = "Credit";
    public string WrittenOff { get; init; } = "Written off";
    public string Total { get; init; } = "Total";
    public string AmountToPay { get; init; } = "Amount to Pay";
    public string PaymentInstructions { get; init; } = "Payment Instructions";
    public string TermsAndConditions { get; init; } = "Terms & Conditions";

    /// <summary>The label on a custom fee that the owner left unnamed.</summary>
    public string Fee { get; init; } = "Fee";

    /// <summary>The processing-fee row, with {0} for the payment providers.</summary>
    public string ProcessingFee { get; init; } = "{0} processing fee";

    /// <summary>The processing-fee row when no provider is connected yet.</summary>
    public string PaymentProcessingFee { get; init; } = "Payment processing fee";

    /// <summary>The sentence a document whose prices hold the tax prints above the tax they include.</summary>
    public string PricesIncludeTax { get; init; } = InvoiceHtmlRenderer.PricesIncludeTaxNote;

    /// <summary>The name the tax rows print, such as "DPH". Null keeps the name the tax system and its parts already carry.</summary>
    public string? TaxName { get; init; }

    /// <summary>The tax wording the renderer otherwise takes from its translation provider, such as the summary's headings and the supply date's label. Null keeps the provider's.</summary>
    public ITranslationProvider? TaxWords { get; init; }

    /// <summary>The words a line's unit prints in, by the app's own unit names. Units it does not list print as they are.</summary>
    public IReadOnlyDictionary<string, string>? Units { get; init; }

    /// <summary>The .NET format the document's dates are written in.</summary>
    public string DateFormat { get; init; } = "MMMM d, yyyy";

    /// <summary>The separators amounts are written with, the currency symbol then following the number. Null writes the symbol first, with the invariant separators.</summary>
    public NumberFormatInfo? Numbers { get; init; }

    /// <summary>The currency whose amounts due print without the currency code after them, as its symbol already names it at home.</summary>
    public string? HomeCurrency { get; init; }

    /// <summary>Writes the symbol before the number, as "$ 1.076.580,00" is written in Colombia, where the separators alone would put it after.</summary>
    public bool SymbolFirst { get; init; }

    /// <summary>The symbol the home currency prints with instead of the one passed in, such as "$" for pesos in Colombia.</summary>
    public string? LocalSymbol { get; init; }

    public string FormatDate(DateTime date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>An amount with its currency symbol, such as "$1,250.00" or "1 250,00 Kč".</summary>
    public string Money(decimal amount, string symbol, int decimals, string? currency)
    {
        if (Numbers is { } numbers)
        {
            string number = amount.ToString("N" + decimals, numbers);
            if (string.IsNullOrEmpty(symbol))
                return number;
            if (LocalSymbol != null && string.Equals(currency ?? HomeCurrency, HomeCurrency, StringComparison.OrdinalIgnoreCase))
                symbol = LocalSymbol;
            return SymbolFirst ? symbol + "\u00A0" + number : number + "\u00A0" + symbol;
        }
        return symbol + (MoneyFormat.IsRupees(currency)
            ? MoneyFormat.Number(amount, "INR", decimals)
            : amount.ToString($"N{decimals}", CultureInfo.InvariantCulture));
    }

    /// <summary>The currency code printed after an amount due, with its leading space, or nothing when the symbol already names it.</summary>
    public string CodeSuffix(string? currency) =>
        string.IsNullOrEmpty(currency) || string.Equals(currency, HomeCurrency, StringComparison.OrdinalIgnoreCase) ? string.Empty : $" {currency}";

    public string Percent(decimal percent) =>
        Numbers is { } numbers ? percent.ToString("0.####", numbers) + "\u00A0%" : SalesTax.TaxCodeNames.Percent(percent);

    /// <summary>A plain number such as an exchange rate, with up to six places.</summary>
    public string Number(decimal value) => value.ToString("0.######", Numbers ?? NumberFormatInfo.InvariantInfo);

    public string Unit(string unit) => Units != null && Units.TryGetValue(unit, out var word) ? word : unit;
}

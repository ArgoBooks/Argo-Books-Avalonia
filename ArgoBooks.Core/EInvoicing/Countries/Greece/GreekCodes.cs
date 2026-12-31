using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>The myDATA code lists Argo uses: invoice types, VAT categories, payment means, units and the classification pairs AADE accepts.</summary>
public static class GreekCodes
{
    private static readonly HashSet<string> EuCountries =
        ["AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK"];

    /// <summary>The invoice types Argo issues, from AADE's InvoiceType list.</summary>
    public static readonly IReadOnlySet<string> InvoiceTypes = new HashSet<string>
    {
        "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "2.1", "2.2", "2.3", "2.4", "5.1", "5.2", "11.1", "11.2", "11.3", "11.4", "11.5"
    };

    public static bool IsEu(string? countryCode) => countryCode != null && EuCountries.Contains(countryCode.ToUpperInvariant());

    public static bool IsGreek(string? countryCode) => string.IsNullOrEmpty(countryCode) || countryCode.Equals("GR", StringComparison.OrdinalIgnoreCase);

    /// <summary>The type an invoice takes from its customer and lines: 1.x for goods, 2.x for services, 11.x for a consumer, by where the customer is.</summary>
    public static string BaseType(EInvoiceParty buyer, bool services)
    {
        if (buyer.IsConsumer)
            return services ? "11.2" : "11.1";
        var country = buyer.Address.CountryCode;
        var place = IsGreek(country) ? 1 : IsEu(country) ? 2 : 3;
        return (services ? "2." : "1.") + place;
    }

    /// <summary>Whether a type needs the customer's tax number and address, as AADE asks of types 1, 2 and 5.</summary>
    public static bool NeedsCounterpart(string type) => type.StartsWith("1.", StringComparison.Ordinal) || type.StartsWith("2.", StringComparison.Ordinal)
        || type.StartsWith("5.", StringComparison.Ordinal);

    /// <summary>Whether a type cites the MARK of the invoice it corrects or adds to.</summary>
    public static bool Correlates(string type) => type is "1.6" or "2.4" or "5.1" or "11.4";

    /// <summary>The myDATA VAT category a rate falls in, or 7 for no VAT.</summary>
    public static int VatCategoryFor(decimal? percent) => percent switch
    {
        24m => 1, 13m => 2, 6m => 3, 17m => 4, 9m => 5, 4m => 6, 3m => 9,
        _ => 7
    };

    /// <summary>The exemption a no-VAT line takes from its EN 16931 category when its tax code doesn't name one.</summary>
    public static int? ExemptionFor(string category) => category switch
    {
        EInvoiceVatCategories.IntraCommunity => 14,
        EInvoiceVatCategories.Export => 8,
        EInvoiceVatCategories.ReverseCharge => 16,
        EInvoiceVatCategories.OutOfScope => 1,
        _ => null
    };

    /// <summary>myDATA's payment method (1 to 8) for a UNCL 4461 means code, and GOBL's key for it.</summary>
    public static (int Type, string Key) PaymentMeans(string? meansCode, string? account, bool consumer) => meansCode switch
    {
        "10" => (3, "cash"),
        "20" => (4, "cheque"),
        "30" or "31" or "42" or "58" => account != null && !account.StartsWith("GR", StringComparison.OrdinalIgnoreCase)
            ? (2, "credit-transfer+foreign") : (1, "credit-transfer"),
        "48" or "54" or "55" => (7, "card"),
        "68" => (6, "online"),
        _ => consumer ? (3, "cash") : (5, "promissory-note")
    };

    /// <summary>myDATA's measurement unit (1 pieces to 7 other) for a UN/ECE unit code.</summary>
    public static int MeasurementUnit(string? unitCode) => unitCode switch
    {
        "C62" or "H87" or "EA" or "XPP" => 1,
        "KGM" => 2,
        "LTR" => 3,
        "MTR" => 4,
        "MTK" => 5,
        "MTQ" => 6,
        _ => 7
    };

    /// <summary>The UN/ECE unit code for a myDATA measurement unit; pieces and other cases are both a count.</summary>
    public static string UnitCode(string? measurementUnit) => measurementUnit?.Trim() switch
    {
        "2" => "KGM",
        "3" => "LTR",
        "4" => "MTR",
        "5" => "MTK",
        "6" => "MTQ",
        _ => "C62"
    };

    // From AADE's combination tables for the income categories the settings offer; types 1.6, 2.4 and 5.1 take the pairs of the invoice they cite.
    private static readonly Dictionary<string, Dictionary<string, string[]>> Income = new()
    {
        ["1.1"] = new()
        {
            ["category1_1"] = ["E3_561_001", "E3_561_002", "E3_561_007"],
            ["category1_2"] = ["E3_561_001", "E3_561_002", "E3_561_007"],
            ["category1_3"] = ["E3_561_001", "E3_561_002", "E3_561_007", "E3_563"],
            ["category1_4"] = ["E3_880_001"],
            ["category1_5"] = ["E3_561_002", "E3_561_007", "E3_562", "E3_563", "E3_564", "E3_565", "E3_566", "E3_567", "E3_568", "E3_570"]
        },
        ["1.2"] = new()
        {
            ["category1_1"] = ["E3_561_005", "E3_561_007"],
            ["category1_2"] = ["E3_561_005", "E3_561_007"],
            ["category1_3"] = ["E3_561_005", "E3_561_007"],
            ["category1_4"] = ["E3_880_003"],
            ["category1_5"] = ["E3_561_005", "E3_561_007", "E3_562", "E3_570"]
        },
        ["1.3"] = new()
        {
            ["category1_1"] = ["E3_561_006", "E3_561_007"],
            ["category1_2"] = ["E3_561_006", "E3_561_007"],
            ["category1_3"] = ["E3_561_006", "E3_561_007"],
            ["category1_4"] = ["E3_880_004"],
            ["category1_5"] = ["E3_561_006", "E3_561_007", "E3_562", "E3_570"]
        },
        ["2.1"] = new()
        {
            ["category1_3"] = ["E3_561_001", "E3_561_002", "E3_561_007", "E3_563"],
            ["category1_5"] = ["E3_561_007", "E3_562", "E3_563", "E3_564", "E3_565", "E3_566", "E3_567", "E3_568", "E3_570"]
        },
        ["2.2"] = new()
        {
            ["category1_3"] = ["E3_561_005", "E3_561_007", "E3_563"],
            ["category1_5"] = ["E3_561_005", "E3_561_007", "E3_562", "E3_570"]
        },
        ["2.3"] = new()
        {
            ["category1_3"] = ["E3_561_006", "E3_561_007", "E3_563"],
            ["category1_5"] = ["E3_561_006", "E3_561_007", "E3_562", "E3_570"]
        },
        ["11.1"] = new()
        {
            ["category1_1"] = ["E3_561_003", "E3_561_004", "E3_561_005", "E3_561_006", "E3_561_007"],
            ["category1_2"] = ["E3_561_003", "E3_561_004", "E3_561_005", "E3_561_006", "E3_561_007"],
            ["category1_3"] = ["E3_561_003", "E3_561_004", "E3_561_005", "E3_561_006", "E3_561_007", "E3_563"],
            ["category1_4"] = ["E3_880_002", "E3_880_003", "E3_880_004", "E3_561_007"],
            ["category1_5"] = ["E3_561_007", "E3_562", "E3_563", "E3_570"]
        },
        ["11.2"] = new()
        {
            ["category1_3"] = ["E3_561_003", "E3_561_005", "E3_561_006", "E3_561_007", "E3_563"],
            ["category1_5"] = ["E3_561_007", "E3_562", "E3_563", "E3_570"]
        }
    };

    private static readonly string[] Services =
    [
        "E3_585_001", "E3_585_002", "E3_585_004", "E3_585_005", "E3_585_006", "E3_585_008", "E3_585_009", "E3_585_011", "E3_585_012",
        "E3_585_013", "E3_585_014", "E3_585_015", "E3_585_016", "E3_586", "E3_581_003"
    ];

    private static readonly string[] General =
    [
        .. Services, "E3_102_001", "E3_102_003", "E3_102_004", "E3_102_005", "E3_202_001", "E3_202_003", "E3_202_004",
        "E3_302_001", "E3_302_003", "E3_302_004", "E3_313_001", "E3_313_003", "E3_313_004"
    ];

    // AADE's expense pairs for a received sales invoice (1.1) and services invoice (2.1); other received types use the sales invoice's.
    private static readonly Dictionary<string, Dictionary<string, string[]>> Expense = new()
    {
        ["1.1"] = new()
        {
            ["category2_1"] = ["E3_102_001", "E3_102_003", "E3_102_006", "E3_313_001", "E3_313_005"],
            ["category2_2"] = ["E3_202_001", "E3_202_005", "E3_302_001", "E3_302_005"],
            ["category2_3"] = Services,
            ["category2_4"] = [.. General, "E3_882_001", "E3_883_001"],
            ["category2_5"] = [.. General, "E3_882_001", "E3_883_001"],
            ["category2_7"] = ["E3_882_001", "E3_883_001"]
        },
        ["2.1"] = new()
        {
            ["category2_1"] = ["E3_102_001", "E3_102_003", "E3_102_006", "E3_313_001", "E3_313_005"],
            ["category2_2"] = ["E3_202_001", "E3_202_005", "E3_302_001", "E3_302_005"],
            ["category2_3"] = Services,
            ["category2_4"] = General,
            ["category2_5"] = [.. General, "E3_882_001", "E3_883_001"],
            ["category2_7"] = ["E3_882_001", "E3_882_003", "E3_882_004", "E3_883_001", "E3_883_003", "E3_883_004"]
        }
    };

    /// <summary>The income categories a type takes; 11.3 to 11.5 take those of 11.1.</summary>
    public static IReadOnlyCollection<string> IncomeCategories(string type) => IncomeTable(type).Keys;

    /// <summary>An income type that AADE accepts with the category on this invoice type: the one wanted when it fits, otherwise the closest.</summary>
    public static string IncomeType(string invoiceType, string category, string? wanted)
    {
        var allowed = IncomeTable(invoiceType).GetValueOrDefault(category) ?? [];
        if (wanted != null && allowed.Contains(wanted))
            return wanted;
        var preferred = invoiceType switch
        {
            "1.2" or "2.2" => "E3_561_005",
            "1.3" or "2.3" => "E3_561_006",
            _ when invoiceType.StartsWith("11.", StringComparison.Ordinal) => "E3_561_003",
            _ => "E3_561_001"
        };
        return new[] { preferred, "E3_562", "E3_561_007" }.FirstOrDefault(allowed.Contains) ?? allowed.FirstOrDefault() ?? wanted ?? preferred;
    }

    /// <summary>An expense type AADE accepts with the category on a received invoice of this type: the one wanted when it fits, otherwise the closest.</summary>
    public static string ExpenseType(string receivedType, string category, string? wanted)
    {
        var allowed = Expense.GetValueOrDefault(receivedType == "2.1" ? "2.1" : "1.1")!.GetValueOrDefault(category) ?? [];
        if (wanted != null && allowed.Contains(wanted))
            return wanted;
        var preferred = category switch
        {
            "category2_1" => "E3_102_001",
            "category2_2" => "E3_202_001",
            "category2_7" => "E3_882_001",
            _ => "E3_585_016"
        };
        return allowed.Contains(preferred) ? preferred : allowed.FirstOrDefault() ?? wanted ?? preferred;
    }

    /// <summary>The VAT classification a supplier invoice takes: VAT_362 for fixed assets, VAT_361 for everything else bought in Greece.</summary>
    public static string ExpenseVatType(string category) => category == "category2_7" ? "VAT_362" : "VAT_361";

    private static Dictionary<string, string[]> IncomeTable(string type) =>
        Income.GetValueOrDefault(type.StartsWith("11.", StringComparison.Ordinal) && type != "11.2" ? "11.1" : type) ?? Income["1.1"];
}

/// <summary>The Greek tax number, ΑΦΜ: nine digits whose last is a check digit.</summary>
public static class GreekTaxNumber
{
    /// <summary>The nine digits without the EL or GR prefix, spaces and dots, or null when there aren't nine digits.</summary>
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim().ToUpperInvariant();
        if (text.StartsWith("EL", StringComparison.Ordinal) || text.StartsWith("GR", StringComparison.Ordinal))
            text = text[2..];
        var digits = new string(text.Where(c => !char.IsWhiteSpace(c) && c is not '.' and not '-').ToArray());
        return digits.Length == 9 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    public static bool IsValid(string? value)
    {
        if (Clean(value) is not { } digits || digits == "000000000")
            return false;
        var sum = 0;
        for (var i = 0; i < 8; i++)
            sum += (digits[i] - '0') << (8 - i);
        return sum % 11 % 10 == digits[8] - '0';
    }
}

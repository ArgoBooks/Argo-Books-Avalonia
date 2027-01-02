using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>What a form line holds, which decides how its amount is worked out. An allowance comes off the profit after the expenses are totalled, an adjustment is added back to the profit per accounts, and a balance is a figure from the Balance Sheet.</summary>
public enum TaxLineKind { Income, Total, CostOfGoods, Purchases, Expense, Meals, Vehicle, Home, Other, Fixed, Allowance, Adjustment, Balance }

/// <summary>One line of a tax form. Pickable lines are the ones an expense category can be put on.</summary>
public sealed record TaxLine(string Code, string Number, string Name, TaxLineKind Kind, bool Pickable, string? Parent = null);

/// <summary>The lines of each form, in the order the forms print them.</summary>
public static class TaxLines
{
    /// <summary>The stored choice for a category the user keeps off the return.</summary>
    public const string LeftOut = "none";

    public static IReadOnlyList<TaxLine> For(TaxForm form) => form switch
    {
        TaxForm.T2125 => T2125,
        TaxForm.SA103S => SA103S,
        TaxForm.SA103F => SA103F,
        TaxForm.BpiSchedule => Bpi,
        TaxForm.IR3B => Ir3b,
        TaxForm.Form11 => Form11,
        TaxForm.Itr3 or TaxForm.Itr4 => IndiaFor(form),
        _ => ScheduleC
    };

    public static TaxLine? Find(TaxForm form, string code) =>
        For(form).FirstOrDefault(l => l.Code == code);

    private sealed record IndiaCache(IndiaIncomeTaxRules? Rules, TaxLine[] Itr3, TaxLine[] Itr4);

    private static IndiaCache? _india;

    /// <summary>India's lines come from the rules file, numbered as the newest tax year's forms number them; ITR-3's are its trading account and profit and loss.</summary>
    private static TaxLine[] IndiaFor(TaxForm form)
    {
        var rules = IndiaIncomeTaxRulesService.Rules;
        var cache = _india;
        if (cache == null || !ReferenceEquals(cache.Rules, rules))
        {
            var formYear = rules?.Years.MaxBy(y => y.From)?.FormYear ?? string.Empty;
            _india = cache = new IndiaCache(rules,
                IndiaLines(rules?.FormLines("ITR-3", formYear), l => l.Part is "trading" or "profitAndLoss"),
                IndiaLines(rules?.FormLines("ITR-4", formYear), _ => true));
        }
        return form == TaxForm.Itr3 ? cache.Itr3 : cache.Itr4;
    }

    private static TaxLine[] IndiaLines(IndiaTaxFormLines? lines, Func<IndiaTaxLineEntry, bool> include) =>
        lines?.Lines.Where(include).Select(IndiaLine).ToArray() ?? [];

    public static TaxLine IndiaLine(IndiaTaxLineEntry entry) =>
        new(entry.Code, entry.Number, entry.Name, Enum.Parse<TaxLineKind>(entry.Kind), entry.Pickable);

    private static TaxLine Line(string code, string name, TaxLineKind kind, bool pickable = false) =>
        new(code, code, name, kind, pickable);

    // Schedule C codes carry a "C" prefix so they never collide with a T2125 code in stored choices.
    private static TaxLine Sc(string number, string name, TaxLineKind kind, bool pickable = false) =>
        new("C" + number, number, name, kind, pickable);

    // A line inside a parent line is picked by the user but summed into the parent on the summary.
    private static TaxLine Inside(string parent, string code, string name, TaxLineKind kind) =>
        new(parent + code, parent, name, kind, true, parent);

    private static TaxLine ScInside(string number, string code, string name, TaxLineKind kind) =>
        new("C" + number + code, number, name, kind, true, "C" + number);

    // The UK's short and full pages share codes, named after the full pages' boxes, so a category's choice carries from one to the other.
    private static TaxLine Box(string code, string number, string name, TaxLineKind kind, bool pickable = false) =>
        new(code, number, name, kind, pickable);

    private static TaxLine InBox(string code, string number, string name, TaxLineKind kind, string parent) =>
        new(code, number, name, kind, true, parent);

    private static readonly TaxLine[] T2125 =
    [
        Line("3A", "Gross sales, commissions, or fees (include GST/HST collected or collectible)", TaxLineKind.Income),
        Line("3B", "GST/HST, provincial sales tax, returns, allowances, discounts, and GST/HST adjustments (included in amount 3A)", TaxLineKind.Income),
        Line("8000", "Adjusted gross sales (amount 3G) or adjusted professional fees (amount 3N)", TaxLineKind.Total),
        Line("8230", "Other income", TaxLineKind.Income),
        Line("8299", "Gross business or professional income", TaxLineKind.Total),
        Line("8300", "Opening inventory (include raw materials, goods in process, and finished goods)", TaxLineKind.Purchases),
        Line("8320", "Purchases during the year (net of returns, allowances, and discounts)", TaxLineKind.Purchases, true),
        Line("8340", "Direct wage costs", TaxLineKind.CostOfGoods, true),
        Line("8360", "Subcontracts", TaxLineKind.CostOfGoods, true),
        Line("8450", "Other costs", TaxLineKind.CostOfGoods, true),
        Line("8500", "Closing inventory (include raw materials, goods in process, and finished goods)", TaxLineKind.Total),
        Line("8518", "Cost of goods sold", TaxLineKind.Total),
        Line("8519", "Gross profit (or loss)", TaxLineKind.Total),
        Line("8521", "Advertising", TaxLineKind.Expense, true),
        Line("8523", "Meals and entertainment", TaxLineKind.Meals, true),
        Line("8590", "Bad debts", TaxLineKind.Expense, true),
        Line("8690", "Insurance", TaxLineKind.Expense, true),
        Line("8710", "Interest and bank charges", TaxLineKind.Expense, true),
        Line("8760", "Business taxes, licences, and memberships", TaxLineKind.Expense, true),
        Line("8810", "Office expenses", TaxLineKind.Expense, true),
        Line("8811", "Office stationery and supplies", TaxLineKind.Expense, true),
        Line("8860", "Professional fees (includes legal and accounting fees)", TaxLineKind.Expense, true),
        Line("8871", "Management and administration fees", TaxLineKind.Expense, true),
        Line("8910", "Rent", TaxLineKind.Expense, true),
        Line("8960", "Repairs and maintenance", TaxLineKind.Expense, true),
        Line("9060", "Salaries, wages, and benefits (including employer's contributions)", TaxLineKind.Expense, true),
        Line("9180", "Property taxes", TaxLineKind.Expense, true),
        Line("9200", "Travel expenses", TaxLineKind.Expense, true),
        Line("9220", "Utilities", TaxLineKind.Expense, true),
        Line("9224", "Fuel costs (except for motor vehicles)", TaxLineKind.Expense, true),
        Line("9275", "Delivery, freight, and express", TaxLineKind.Expense, true),
        Line("9281", "Motor vehicle expenses (not including CCA)", TaxLineKind.Vehicle, true),
        Inside("9281", "P", "Business parking fees", TaxLineKind.Expense),
        Inside("9281", "I", "Vehicle loan interest", TaxLineKind.Vehicle),
        Inside("9281", "L", "Vehicle leasing", TaxLineKind.Vehicle),
        Line("9936", "Capital cost allowance (CCA)", TaxLineKind.Fixed),
        Line("9270", "Other expenses (specify)", TaxLineKind.Other, true),
        Line("9368", "Total expenses", TaxLineKind.Total),
        Line("9369", "Net income (loss) before adjustments", TaxLineKind.Total),
        Line("9945", "Business-use-of-home expenses", TaxLineKind.Home, true),
        Line("9946", "Your net income (loss)", TaxLineKind.Total)
    ];

    private static readonly TaxLine[] ScheduleC =
    [
        Sc("1", "Gross receipts or sales", TaxLineKind.Income),
        Sc("2", "Returns and allowances", TaxLineKind.Income),
        Sc("3", "Net receipts", TaxLineKind.Total),
        Sc("4", "Cost of goods sold", TaxLineKind.Total),
        Sc("5", "Gross profit", TaxLineKind.Total),
        Sc("6", "Other income, including federal and state gasoline or fuel tax credit or refund", TaxLineKind.Income),
        Sc("7", "Gross income", TaxLineKind.Total),
        Sc("8", "Advertising", TaxLineKind.Expense, true),
        Sc("9", "Car and truck expenses", TaxLineKind.Vehicle, true),
        ScInside("9", "P", "Parking fees and tolls", TaxLineKind.Expense),
        Sc("10", "Commissions and fees", TaxLineKind.Expense, true),
        Sc("11", "Contract labor", TaxLineKind.Expense, true),
        Sc("12", "Depletion", TaxLineKind.Expense, true),
        Sc("13", "Depreciation and section 179 expense deduction (not included in Part III)", TaxLineKind.Fixed),
        Sc("14", "Employee benefit programs (other than on line 19)", TaxLineKind.Expense, true),
        Sc("15", "Insurance (other than health)", TaxLineKind.Expense, true),
        Sc("16a", "Mortgage (paid to banks, etc.)", TaxLineKind.Expense, true),
        Sc("16b", "Vehicle loan", TaxLineKind.Vehicle, true),
        Sc("16c", "Other interest", TaxLineKind.Expense, true),
        Sc("17", "Legal and professional services", TaxLineKind.Expense, true),
        Sc("18", "Office expense", TaxLineKind.Expense, true),
        Sc("19", "Pension and profit-sharing plans", TaxLineKind.Expense, true),
        Sc("20a", "Rent or lease: vehicles, machinery, and equipment", TaxLineKind.Expense, true),
        ScInside("20a", "L", "Vehicle lease", TaxLineKind.Vehicle),
        Sc("20b", "Rent or lease: other business property", TaxLineKind.Expense, true),
        Sc("21", "Repairs and maintenance", TaxLineKind.Expense, true),
        Sc("22", "Supplies (not included in Part III)", TaxLineKind.Expense, true),
        Sc("23", "Taxes and licenses", TaxLineKind.Expense, true),
        Sc("24a", "Travel", TaxLineKind.Expense, true),
        Sc("24b", "Deductible meals", TaxLineKind.Meals, true),
        Sc("25", "Utilities", TaxLineKind.Expense, true),
        Sc("26", "Wages (less employment credits)", TaxLineKind.Expense, true),
        Sc("27b", "Other expenses", TaxLineKind.Other, true),
        Sc("28", "Total expenses before expenses for business use of home", TaxLineKind.Total),
        Sc("29", "Tentative profit or (loss)", TaxLineKind.Total),
        Sc("30", "Expenses for business use of your home", TaxLineKind.Home),
        Sc("31", "Net profit or (loss)", TaxLineKind.Total),
        Sc("35", "Inventory at beginning of year", TaxLineKind.Purchases),
        Sc("36", "Purchases less cost of items withdrawn for personal use", TaxLineKind.Purchases, true),
        Sc("37", "Cost of labor", TaxLineKind.CostOfGoods, true),
        Sc("38", "Materials and supplies", TaxLineKind.CostOfGoods, true),
        Sc("39", "Other costs", TaxLineKind.CostOfGoods, true),
        Sc("41", "Inventory at end of year", TaxLineKind.Total),
        Sc("42", "Cost of goods sold", TaxLineKind.Total)
    ];

    private static readonly TaxLine[] SA103S =
    [
        Box("S9", "9", "Your turnover: the takings, fees, sales or money earned by your business", TaxLineKind.Income),
        Box("U17", "11", "Costs of goods bought for resale or goods used", TaxLineKind.Expense, true),
        Box("U20", "12", "Car, van and travel expenses, after private use proportion", TaxLineKind.Expense, true),
        InBox("U20V", "12", "Car and van costs", TaxLineKind.Vehicle, "U20"),
        Box("U19", "13", "Wages, salaries and other staff costs", TaxLineKind.Expense, true),
        Box("U21", "14", "Rent, rates, power and insurance costs", TaxLineKind.Expense, true),
        InBox("U21H", "14", "Home costs", TaxLineKind.Home, "U21"),
        Box("U22", "15", "Repairs and maintenance of property and equipment", TaxLineKind.Expense, true),
        Box("U28", "16", "Accountancy, legal and other professional fees", TaxLineKind.Expense, true),
        Box("S17", "17", "Interest and bank and credit card financial charges", TaxLineKind.Expense),
        InBox("U25", "17", "Interest on bank and other loans", TaxLineKind.Expense, "S17"),
        InBox("U25V", "17", "Vehicle loan interest", TaxLineKind.Vehicle, "S17"),
        InBox("U26", "17", "Bank, credit card and other financial charges", TaxLineKind.Expense, "S17"),
        Box("U23", "18", "Phone, fax, stationery and other office costs", TaxLineKind.Expense, true),
        Box("U30", "19", "Other allowable business expenses", TaxLineKind.Other, true),
        InBox("U18", "19", "Construction industry: payments to subcontractors", TaxLineKind.Expense, "U30"),
        InBox("U24", "19", "Advertising costs", TaxLineKind.Expense, "U30"),
        InBox("U27", "19", "Irrecoverable debts written off", TaxLineKind.Expense, "U30"),
        Box("S20", "20", "Total allowable expenses", TaxLineKind.Total),
        Box("S21", "21", "Net profit", TaxLineKind.Total),
        Box("S22", "22", "Net loss", TaxLineKind.Total),
        Box("S23", "23", "Annual Investment Allowance", TaxLineKind.Allowance),
        Box("S28", "28", "Net business profit for tax purposes", TaxLineKind.Total),
        Box("S32", "32", "Net business loss for tax purposes", TaxLineKind.Total)
    ];

    private static readonly TaxLine[] SA103F =
    [
        Box("F15", "15", "Your turnover: the takings, fees, sales or money earned by your business", TaxLineKind.Income),
        Box("U17", "17", "Cost of goods bought for resale or goods used", TaxLineKind.Expense, true),
        Box("U18", "18", "Construction industry: payments to subcontractors", TaxLineKind.Expense, true),
        Box("U19", "19", "Wages, salaries and other staff costs", TaxLineKind.Expense, true),
        Box("U20", "20", "Car, van and travel expenses", TaxLineKind.Expense, true),
        InBox("U20V", "20", "Car and van costs", TaxLineKind.Vehicle, "U20"),
        Box("U21", "21", "Rent, rates, power and insurance costs", TaxLineKind.Expense, true),
        InBox("U21H", "21", "Home costs", TaxLineKind.Home, "U21"),
        Box("U22", "22", "Repairs and maintenance of property and equipment", TaxLineKind.Expense, true),
        Box("U23", "23", "Phone, fax, stationery and other office costs", TaxLineKind.Expense, true),
        Box("U24", "24", "Advertising and business entertainment costs", TaxLineKind.Expense, true),
        Box("U25", "25", "Interest on bank and other loans", TaxLineKind.Expense, true),
        InBox("U25V", "25", "Vehicle loan interest", TaxLineKind.Vehicle, "U25"),
        Box("U26", "26", "Bank, credit card and other financial charges", TaxLineKind.Expense, true),
        Box("U27", "27", "Irrecoverable debts written off", TaxLineKind.Expense, true),
        Box("U28", "28", "Accountancy, legal and other professional fees", TaxLineKind.Expense, true),
        Box("U30", "30", "Other business expenses", TaxLineKind.Other, true),
        Box("F31", "31", "Total expenses", TaxLineKind.Total),
        Box("F47", "47", "Net profit", TaxLineKind.Total),
        Box("F48", "48", "Net loss", TaxLineKind.Total),
        Box("F49", "49", "Annual Investment Allowance", TaxLineKind.Allowance),
        Box("F57", "57", "Total capital allowances", TaxLineKind.Total),
        Box("F64", "64", "Net business profit for tax purposes", TaxLineKind.Total),
        Box("F65", "65", "Net business loss for tax purposes", TaxLineKind.Total)
    ];

    // Australian codes are "A" and the schedule's label letter; the stock labels K and M, which the schedule uses twice, and the income label J get codes of their own.
    private static readonly TaxLine[] Bpi =
    [
        Box("AIJ", "J", "Other business income", TaxLineKind.Income),
        Box("AIT", "", "Total business income", TaxLineKind.Total),
        Box("ASK", "K", "Opening stock", TaxLineKind.Purchases),
        Box("AL", "L", "Purchases and other costs", TaxLineKind.Purchases, true),
        Box("ASM", "M", "Closing stock", TaxLineKind.Total),
        Box("ACS", "", "Cost of sales", TaxLineKind.Total),
        Box("AF", "F", "Contractor, sub-contractor and commission expenses", TaxLineKind.Expense, true),
        Box("AG", "G", "Superannuation expenses", TaxLineKind.Expense, true),
        Box("AI", "I", "Bad debts", TaxLineKind.Expense, true),
        Box("AJ", "J", "Lease expenses", TaxLineKind.Expense, true),
        InBox("AJV", "J", "Vehicle lease", TaxLineKind.Vehicle, "AJ"),
        Box("AK", "K", "Rent expenses", TaxLineKind.Expense, true),
        Box("AQ", "Q", "Interest expenses within Australia", TaxLineKind.Expense, true),
        InBox("AQV", "Q", "Vehicle loan interest", TaxLineKind.Vehicle, "AQ"),
        Box("AR", "R", "Interest expenses overseas", TaxLineKind.Expense, true),
        Box("AM", "M", "Depreciation expenses", TaxLineKind.Fixed),
        Box("AN", "N", "Motor vehicle expenses", TaxLineKind.Vehicle, true),
        Box("AO", "O", "Repairs and maintenance", TaxLineKind.Expense, true),
        Box("AP", "P", "All other expenses", TaxLineKind.Other, true),
        InBox("APH", "P", "Home costs", TaxLineKind.Home, "AP"),
        Box("AT", "T", "Total expenses", TaxLineKind.Total),
        Box("AC", "C", "Net income or loss from business this year", TaxLineKind.Total)
    ];

    // The schedule prints no name for boxes 5, 6 and 27, only the sums that fill them.
    private static readonly TaxLine[] Ir3b =
    [
        Box("N1", "1", "Sales", TaxLineKind.Income),
        Box("N2", "2", "Opening stock", TaxLineKind.Purchases),
        Box("N3", "3", "Purchases", TaxLineKind.Purchases, true),
        Box("N4", "4", "Closing stock", TaxLineKind.Purchases),
        Box("N5", "5", "Cost of sales", TaxLineKind.Total),
        Box("N6", "6", "Sales less cost of sales", TaxLineKind.Total),
        Box("N7", "7", "Other income", TaxLineKind.Income),
        Box("N8", "8", "Total gross income", TaxLineKind.Total),
        Box("N9", "9", "Accident compensation levies paid to ACC", TaxLineKind.Expense, true),
        Box("N10", "10", "Advertising", TaxLineKind.Expense, true),
        Box("N11", "11", "Bad debts", TaxLineKind.Expense, true),
        Box("N12", "12", "Communication", TaxLineKind.Expense, true),
        Box("N13", "13", "Depreciation", TaxLineKind.Fixed),
        Box("N14", "14", "Entertainment", TaxLineKind.Meals, true),
        Box("N15", "15", "Home office", TaxLineKind.Home, true),
        Box("N16", "16", "Insurance", TaxLineKind.Expense, true),
        Box("N17", "17", "Interest", TaxLineKind.Expense, true),
        Box("N18", "18", "Legal and accounting", TaxLineKind.Expense, true),
        Box("N19", "19", "Motor vehicle", TaxLineKind.Vehicle, true),
        Box("N20", "20", "Power", TaxLineKind.Expense, true),
        Box("N21", "21", "Rent and rates", TaxLineKind.Expense, true),
        Box("N22", "22", "Repairs and maintenance", TaxLineKind.Expense, true),
        Box("N23", "23", "Salary and wages", TaxLineKind.Expense, true),
        Box("N24", "24", "Travel and accommodation", TaxLineKind.Expense, true),
        Box("N25", "25", "Other expenses", TaxLineKind.Other, true),
        Box("N26", "26", "Total expenses", TaxLineKind.Total),
        Box("N27", "27", "Total gross income less total expenses", TaxLineKind.Total),
        Box("N29", "29", "Net income", TaxLineKind.Total)
    ];

    // Irish codes are "I" and the 2025 Form 11 line number, which changes from year to year.
    private static readonly TaxLine[] Form11 =
    [
        Box("I128", "128", "Sales / Receipts / Turnover", TaxLineKind.Income),
        Box("I129", "129", "Receipts from Government Agencies (GMS, etc.)", TaxLineKind.Income),
        Box("I130", "130", "Other Trading Income including tax exempt income", TaxLineKind.Income),
        Box("I131", "131", "Purchases", TaxLineKind.Purchases, true),
        Box("I132", "132", "Gross Trading Profits", TaxLineKind.Total),
        Box("I133", "133", "Salaries / Wages", TaxLineKind.Expense, true),
        Box("I134", "134", "Additional Staff Costs", TaxLineKind.Expense, true),
        Box("I135", "135", "Sub-Contractors for the purposes of Relevant Contracts Tax (RCT)", TaxLineKind.Expense, true),
        Box("I136", "136", "Other Sub-Contractors", TaxLineKind.Expense, true),
        Box("I137", "137", "Consultancy, Professional fees", TaxLineKind.Expense, true),
        Box("I138", "138", "Motor, Travel and Subsistence", TaxLineKind.Expense, true),
        InBox("I138V", "138", "Motor expenses", TaxLineKind.Vehicle, "I138"),
        Box("I139", "139", "Repairs / Renewals", TaxLineKind.Expense, true),
        Box("I140", "140", "Rental Expenses", TaxLineKind.Expense, true),
        Box("I141", "141", "Depreciation, Goodwill / Capital write-off", TaxLineKind.Fixed),
        Box("I142", "142(a)", "Provisions including bad debts", TaxLineKind.Expense, true),
        Box("I143", "143", "Other Expenses", TaxLineKind.Other, true),
        InBox("I143E", "143", "Entertainment", TaxLineKind.Expense, "I143"),
        InBox("I143H", "143", "Home costs", TaxLineKind.Home, "I143"),
        Box("I157", "157", "Net Trade Profit per Accounts", TaxLineKind.Total),
        Box("I158", "158", "Net Trade Loss per Accounts", TaxLineKind.Total),
        Box("I160", "160", "Motor Expenses", TaxLineKind.Adjustment),
        Box("I161", "161", "Donations (Political and Charitable) / Entertainment", TaxLineKind.Adjustment),
        Box("I162", "162", "Light, Heat and Phone", TaxLineKind.Adjustment),
        Box("I167", "167", "Other Addbacks", TaxLineKind.Adjustment),
        Box("I108A", "108(a)", "Amount of adjusted net profit for accounting period", TaxLineKind.Total),
        Box("I108B", "108(b)", "Amount of adjusted net loss for accounting period", TaxLineKind.Total),
        Box("I114", "114", "Machinery and Plant", TaxLineKind.Allowance),
        Box("I145", "145", "Cash / Capital introduced", TaxLineKind.Balance),
        Box("I146", "146", "Drawings (Net of Tax and Pension contributions)", TaxLineKind.Balance),
        Box("I147A", "147(a)", "Closing Capital Balance", TaxLineKind.Total),
        Box("I147B", "147(b)", "Closing Capital Balance, if negative", TaxLineKind.Total),
        Box("I148", "148", "Stock, Work in progress, Finished goods", TaxLineKind.Balance),
        Box("I149", "149", "Debtors and Prepayments", TaxLineKind.Balance),
        Box("I150", "150", "Cash / Bank (Debit)", TaxLineKind.Balance),
        Box("I151", "151", "Bank / Loans / Overdraft (Credit)", TaxLineKind.Balance),
        Box("I154", "154", "Creditors and Accruals", TaxLineKind.Balance),
        Box("I155", "155", "Tax Creditors", TaxLineKind.Balance),
        Box("I156A", "156(a)", "Net Assets", TaxLineKind.Total),
        Box("I156B", "156(b)", "Net Assets, if negative", TaxLineKind.Total)
    ];
}

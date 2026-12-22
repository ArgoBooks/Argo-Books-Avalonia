using ArgoBooks.Core.Enums;

namespace ArgoBooks.Core.Services.TaxReturn;

/// <summary>What a form line holds, which decides how its amount is worked out.</summary>
public enum TaxLineKind { Income, Total, CostOfGoods, Purchases, Expense, Meals, Vehicle, Home, Other, Fixed }

/// <summary>One line of a tax form. Pickable lines are the ones an expense category can be put on.</summary>
public sealed record TaxLine(string Code, string Number, string Name, TaxLineKind Kind, bool Pickable, string? Parent = null);

/// <summary>The lines of the T2125 and Schedule C, in the order the forms print them.</summary>
public static class TaxLines
{
    /// <summary>The stored choice for a category the user keeps off the return.</summary>
    public const string LeftOut = "none";

    public static IReadOnlyList<TaxLine> For(TaxForm form) => form == TaxForm.T2125 ? T2125 : ScheduleC;

    public static TaxLine? Find(TaxForm form, string code) =>
        For(form).FirstOrDefault(l => l.Code == code);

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
}

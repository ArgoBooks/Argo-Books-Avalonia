using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's Colombian parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    /// <summary>The Colombian table's columns: job, cédula, contract, monthly salary and ARL risk class.</summary>
    public CoEmployeesTableColumnWidths CoColumnWidths { get; } = new();

    public bool IsColombia => Region == Core.Services.Payroll.PayrollRegion.Colombia;

    private void ApplyCoText()
    {
        EmptyMessage = "Add the people you pay, then run payroll to work out health, pension, ARL, the parafiscales and the social benefits.".Translate();
    }

    /// <summary>The monthly salaries of everyone active, in pesos.</summary>
    private string CoMonthlyPayroll() =>
        CoMoney(_all.Where(e => !e.IsArchived && e.Co != null).Sum(e => e.Co!.MonthlySalary));

    /// <summary>Pesos as the Colombian pages show them: whole pesos with the dollar sign, "$6,500,000".</summary>
    internal static string CoMoney(decimal amount) => MoneyFormat.Format(amount, "COP", "$", 0);
}

public partial class EmployeeDisplayItem
{
    /// <summary>The identity document, such as "CC 43.876.512".</summary>
    [ObservableProperty]
    private string _document = string.Empty;

    [ObservableProperty]
    private string _contract = string.Empty;

    /// <summary>The ARL risk class in roman numerals, as the ARL writes it.</summary>
    [ObservableProperty]
    private string _riskClass = string.Empty;

    /// <summary>A row for a Colombian company: job, cédula, contract, monthly salary and risk class.</summary>
    public static EmployeeDisplayItem ForCo(Employee e, string region)
    {
        EmployeeDisplayItem item = From(e, region);
        item.Status = e.IsArchived ? "Archived".Translate() : "Active".Translate();
        if (e.Co is not { } co)
            return item;

        item.Job = co.JobTitle;
        item.Document = CoDocumentText(co);
        item.Contract = CoContractText(co.Contract);
        item.MonthlyPay = EmployeesPageViewModel.CoMoney(co.MonthlySalary);
        item.RiskClass = CoRiskText(co.RiskClass);
        return item;
    }

    public static string CoDocumentText(CoEmployee co) => CoDocumentText(co.DocumentType, co.DocumentNumber);

    /// <summary>A document as Colombians write it, such as "CC 1.036.654.221".</summary>
    public static string CoDocumentText(string type, string number) =>
        (type switch { "13" => "CC", "22" => "CE", "41" => "PA", "47" => "PEP", "48" => "PPT", _ => type }) + " " + CoDots(number);

    /// <summary>A document number with a point every three digits from the right, as Colombians write it.</summary>
    public static string CoDots(string digits)
    {
        if (digits.Length <= 3 || !digits.All(char.IsAsciiDigit))
            return digits;
        var parts = new List<string>();
        for (int end = digits.Length; end > 0; end -= 3)
            parts.Insert(0, digits[Math.Max(0, end - 3)..end]);
        return string.Join(".", parts);
    }

    public static string CoContractText(CoContract contract) => contract switch
    {
        CoContract.FixedTerm => "Fixed term".Translate(),
        CoContract.ForWork => "For a piece of work".Translate(),
        CoContract.Apprenticeship => "Apprenticeship".Translate(),
        _ => "Open-ended".Translate(),
    };

    public static string CoRiskText(int riskClass) =>
        "Class {0}".TranslateFormat(riskClass switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", _ => "V" });
}

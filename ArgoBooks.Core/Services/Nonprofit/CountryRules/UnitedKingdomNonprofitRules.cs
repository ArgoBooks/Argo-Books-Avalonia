using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Plain receipts with the charity number, Gift Aid declarations, and the Charities SORP's Statement of Financial Activities.</summary>
public sealed partial class UnitedKingdomNonprofitRules : GeneralNonprofitRules
{
    public override string CountryCode => "GB";

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.RegistrationNumber, t.Translate("Registered charity number"),
            t.Translate("From the Charity Commission's register. Gift Aid declarations print it."),
            IsValid: value => CharityNumber().IsMatch(value.Replace(" ", string.Empty)),
            FormatError: t.Translate("Should be the 6 or 7 digit number from the register, or SC or NIC and 6 digits in Scotland and Northern Ireland."))
    ];

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The Statement of Financial Activities shows charitable activities apart from raising funds.");

    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Statement of Financial Activities",
        ShortTitle = "Statement of Financial Activities",
        Columns = ["Unrestricted funds", "Restricted funds", "Endowment funds", "Total funds"],
        Income = "Income from",
        TotalIncome = "Total income",
        Expenses = "Expenditure on",
        TotalExpenses = "Total expenditure",
        Result = "Net income (expenditure)",
        Opening = "Total funds brought forward",
        Closing = "Total funds carried forward",
        OtherIncome = "Other revenue",
        DayFirst = true
    };

    [GeneratedRegex(@"^(\d{6,7}|SC\d{6}|NIC\d{6})$", RegexOptions.IgnoreCase)]
    private static partial Regex CharityNumber();
}

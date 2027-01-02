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

    public override SetupSections Sections => new() { GiftAid = true };

    // A benefit the donor received decides whether a gift can be Gift Aided, so the card asks for it though the receipt doesn't print it.
    public override GiftFields GiftCard => new() { Advantage = true };

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        GiftAdvantageLabel = t.Translate("Benefit received"),
        GiftAdvantageWhatLabel = t.Translate("What the benefit was")
    };

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t) =>
        new(amount, advantage > GiftAid.BenefitLimit(amount)
            ? string.Format(t.Translate("Over the Gift Aid benefit limit of {0}, so this gift can't be claimed."), money(GiftAid.BenefitLimit(amount)))
            : string.Empty);

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("The Statement of Financial Activities shows charitable activities apart from raising funds, with management costs shared between them.");

    // The Charities SORP 2026's activity basis, which tier 2 and 3 charities must use and a tier 1 charity may.
    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = "Statement of Financial Activities",
        ShortTitle = "Statement of Financial Activities",
        Layout = StatementLayout.ByActivity,
        Columns = ["Unrestricted funds", "Restricted income funds", "Endowment funds", "Total funds"],
        Income = "Income and endowments from:",
        Donations = "Donations and legacies",
        TotalIncome = "Total income",
        Expenses = "Expenditure on:",
        RaisingFunds = "Raising funds",
        CharitableActivities = "Charitable activities",
        TotalExpenses = "Total expenditure",
        Result = "Net income/(expenditure)",
        Transfers = "Transfers between funds",
        NetMovement = "Net movement in funds",
        Reconciliation = "Reconciliation of funds:",
        Opening = "Total funds brought forward",
        Closing = "Total funds carried forward",
        OtherIncome = "Other",
        DayFirst = true
    };

    [GeneratedRegex(@"^(\d{6,7}|SC\d{6}|NIC\d{6})$", RegexOptions.IgnoreCase)]
    private static partial Regex CharityNumber();
}

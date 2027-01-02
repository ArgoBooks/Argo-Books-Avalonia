using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>For a country with no rules of its own: a plain receipt listing each donor's gifts in the app's language, and a statement by fund in neutral wording.</summary>
public class GeneralNonprofitRules : NonprofitRules
{
    public override string CountryCode => string.Empty;

    // No tax rule here takes anything off a gift, so the receipt states only what was given.
    public override bool HasEligibleAmount => false;

    public override DonorDocumentText Text(ITranslationProvider t) => base.Text(t) with
    {
        AmountFormat = t.Translate("{0} in gifts"),
        IssueTotalLabel = t.Translate("Gifts in total")
    };

    public override IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t) =>
    [
        new(RegistrationField.RegistrationNumber, t.Translate("Registration number"), t.Translate("Printed on every receipt."))
    ];

    public override string FunctionsHelp(ITranslationProvider t) =>
        t.Translate("Funders and annual reports often ask how much went on programs, management and fundraising.");

    public override IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t)
    {
        var total = gifts.Sum(ledger.GiftAmount);
        yield return new ReceiptRow(donor, gifts.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, gifts,
            total, 0, total, null, ReceiptState.Ready);
    }

    public override GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t) => new(amount, string.Empty);

    public override byte[] Print(ReceiptPrint print) => PlainReceiptPdf.Render(print);

    public override string FileName(ReceiptPrint print) => $"Receipt-{print.Receipt.Number}.pdf";

    public override StatementStyle Statement(ITranslationProvider t) => new()
    {
        Title = t.Translate("Statement of Income and Expenses by Fund"),
        ShortTitle = t.Translate("Income and Expenses by Fund"),
        Columns = [t.Translate("General fund"), t.Translate("Restricted funds"), t.Translate("Endowment fund"), t.Translate("Total")],
        Income = t.Translate("Income"),
        TotalIncome = t.Translate("Total income"),
        Expenses = t.Translate("Expenses"),
        TotalExpenses = t.Translate("Total expenses"),
        Result = t.Translate("Income less expenses"),
        Opening = t.Translate("Funds at the start of the year"),
        Closing = t.Translate("Funds at the end of the year"),
        OtherIncome = t.Translate("Other income"),
        OtherExpenses = t.Translate("Other expenses"),
        Transfers = t.Translate("Transfers between funds"),
        YearEnded = t.Translate("For the year ended {0}"),
        PeriodFromTo = t.Translate("For the period from {0} to {1}"),
        DayFirst = true,
        NumericDates = true
    };
}

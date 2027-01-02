using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>What changes with the country a nonprofit is registered in; app text goes through the translation provider, and text the law fixes does not.</summary>
public abstract class NonprofitRules
{
    /// <summary>The ISO 3166 code of the country the rules are for, such as "CA", or empty for the general rules.</summary>
    public abstract string CountryCode { get; }

    /// <summary>What the Donation receipts page, its buttons, the Issue window and the gift card on a revenue call the donor document.</summary>
    public virtual DonorDocumentText Text(ITranslationProvider t) => DonorDocumentText.Receipts(t);

    /// <summary>The sidebar's name for the page, in English, since the sidebar translates its own labels.</summary>
    public virtual string SidebarName => NonprofitSidebar.DonationReceipts;

    /// <summary>The English words the table's "1-10 of 48 ..." line counts in; a null plural adds an s.</summary>
    public virtual (string Singular, string? Plural) RowNoun => ("receipt", null);

    /// <summary>False where the document states only what was given, so the page, the gift card and the Issue window leave out the advantage and the eligible amount.</summary>
    public virtual bool HasEligibleAmount => true;

    /// <summary>Which of the gift card's optional fields the country's documents use.</summary>
    public virtual GiftFields GiftCard => new() { Advantage = HasEligibleAmount };

    /// <summary>The registration details the setup window's Organization tab asks for, in order.</summary>
    public abstract IReadOnlyList<RegistrationField> RegistrationFields(ITranslationProvider t);

    /// <summary>Which of the setup window's optional parts apply.</summary>
    public virtual SetupSections Sections => new();

    /// <summary>The line above the expense functions table, saying what the split is for in this country.</summary>
    public abstract string FunctionsHelp(ITranslationProvider t);

    /// <summary>The languages a receipt can print in, offered in setup; empty when there is no choice to make.</summary>
    public virtual IReadOnlyList<ReceiptLanguageChoice> ReceiptLanguages(ITranslationProvider t) => [];

    /// <summary>The language a receipt prints in before the organization chooses one.</summary>
    public virtual string DefaultReceiptLanguage(CompanyInfo company) => ReceiptLanguage.English;

    /// <summary>The language the organization's receipts print in: its choice in setup when the country offers one, otherwise the default.</summary>
    public string ReceiptLanguageOf(CompanyInfo company)
    {
        var chosen = company.Nonprofit?.ReceiptLanguage;
        return chosen != null && ReceiptLanguages(DefaultTranslationProvider.Instance).Any(l => l.Code == chosen)
            ? chosen
            : DefaultReceiptLanguage(company);
    }

    /// <summary>The subject and message of the email each receipt goes out with, until the organization writes its own.</summary>
    public virtual EmailText DefaultEmail(string language, string organization, int year, ITranslationProvider t) => new(
        string.Format(t.Translate("Your {0} donation receipt from {1}"), year, organization),
        string.Format(t.Translate("Thank you for your support of {0} in {1}. Your receipt is attached."), organization, year));

    /// <summary>
    /// The documents a donor's gifts not yet receipted would be issued as, each row that can't go out yet carrying its <see cref="ReceiptProblem"/>.
    /// The gifts are paid and valued; <see cref="NonprofitLedger.GiftAmount"/> and <see cref="NonprofitLedger.AdvantageOf"/> give their amounts in the company's currency.
    /// </summary>
    public abstract IEnumerable<ReceiptRow> Rows(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, ITranslationProvider t);

    /// <summary>What the gift card on a revenue shows under the amounts: the amount the donor can claim, or null when no document may be issued, and a line explaining it.</summary>
    public abstract GiftCheck CheckGift(decimal amount, decimal advantage, Func<decimal, string> money, ITranslationProvider t);

    /// <summary>The line under "Ready to issue" on the page.</summary>
    public virtual string ReadyDetail(IReadOnlyList<ReceiptRow> rows, Func<decimal, string> money, ITranslationProvider t) =>
        string.Format(Text(t).AmountFormat, money(rows.Where(r => r.State == ReceiptState.Ready).Sum(r => r.Eligible)));

    /// <summary>The line under the count in the Issue window, such as the range of numbers the receipts will take.</summary>
    public virtual string IssueCountDetail(string firstNumber, string lastNumber, int count, ITranslationProvider t) =>
        string.Format(t.Translate("Numbered {0} to {1}"), firstNumber, lastNumber);

    /// <summary>The donor document as a PDF, in the language the country's rules or the organization's choice call for.</summary>
    public abstract byte[] Print(ReceiptPrint print);

    /// <summary>The file name the document is saved or emailed as.</summary>
    public abstract string FileName(ReceiptPrint print);

    /// <summary>The year-end statement's title and layout.</summary>
    public abstract StatementStyle Statement(ITranslationProvider t);

    /// <summary>A yearly report of the year's gifts that the organization files with the tax authority, or null where there is none.</summary>
    public virtual AuthorityReport? YearlyReport(ITranslationProvider t) => null;

    /// <summary>True where the statement is read with an analysis of expenses by nature and function, offered beside it in the Reports page.</summary>
    public virtual bool AnalysesExpensesByFunction => false;

    /// <summary>The donor's tax number the customer window asks for, or null where a donor document doesn't need one.</summary>
    public virtual DonorIdentifier? DonorTaxId(ITranslationProvider t) => null;

    /// <summary>What setup still needs before a document can be issued: each required registration detail, and the place of issue where the country asks for it. Empty when nothing is missing.</summary>
    public List<string> MissingForIssue(NonprofitSetup? setup, ITranslationProvider t)
    {
        var missing = new List<string>();
        foreach (var field in RegistrationFields(t).Where(f => f.Required))
        {
            var value = setup?.Field(field.Key)?.Trim();
            if (string.IsNullOrEmpty(value))
                missing.Add(string.Format(t.Translate("{0} is missing from setup."), field.Label));
            else if (field.IsValid != null && !field.IsValid(value))
                missing.Add(string.Format(t.Translate("{0} in setup isn't in the right form. {1}"), field.Label, field.FormatError));
        }
        if (Sections.LocationIssued && string.IsNullOrWhiteSpace(setup?.ReceiptLocality))
            missing.Add(string.Format(t.Translate("{0} is missing from setup."), t.Translate("Location issued")));
        return missing;
    }
}

/// <summary>The sidebar's English names for the page.</summary>
public static class NonprofitSidebar
{
    public const string DonationReceipts = "Donation receipts";
}

/// <summary>The codes a receipt language is saved as.</summary>
public static class ReceiptLanguage
{
    public const string English = "en";
    public const string French = "fr";

    /// <summary>French and English on one receipt, French first.</summary>
    public const string FrenchAndEnglish = "fr+en";
}

/// <summary>A language the setup window offers for receipts.</summary>
public sealed record ReceiptLanguageChoice(string Code, string Name);

public sealed record EmailText(string Subject, string Message);

/// <summary>What the gift card shows for a gift: the amount the donor can claim (null when no document may be issued) and why.</summary>
public sealed record GiftCheck(decimal? Eligible, string Hint);

/// <summary>Why a row can't go out yet: its status chip, the Issue window's line with {0} for the donor, the Needs attention card's line with {0} for a count, and the line under the donor's name.</summary>
public sealed record ReceiptProblem(string Status, string LeftOut, string CountFormat, string? Detail = null);

/// <summary>One registration detail the setup window asks for, saved under its key, with an optional format check, the line shown when the check fails, and whether nothing can be issued without it.</summary>
public sealed record RegistrationField(string Key, string Label, string Help, int MaxLength = 20, Func<string, bool>? IsValid = null, string? FormatError = null,
    bool Required = false)
{
    public const string RegistrationNumber = "registrationNumber";
    public const string Ein = "ein";
}

/// <summary>The parts of the setup window only some countries use.</summary>
public sealed record SetupSections
{
    /// <summary>The town or city a receipt must say it was issued in; nothing is issued until it is filled in.</summary>
    public bool LocationIssued { get; init; }

    /// <summary>The expense functions column that marks a category as the direct cost of an event.</summary>
    public bool EventCosts { get; init; }

    /// <summary>The setting that leaves out donors whose year's gifts come to less than a set amount; off where the law decides who needs a document.</summary>
    public bool MinimumGift { get; init; } = true;

    /// <summary>The same setting, applied by the country's rules to each tax year rather than by the receipts page to the calendar year.</summary>
    public bool MinimumByTaxYear { get; init; }

    /// <summary>The Gift Aid page, for donors' declarations and the tax claimed back on their gifts.</summary>
    public bool GiftAid { get; init; }
}

/// <summary>The gift card's optional fields on a revenue.</summary>
public sealed record GiftFields
{
    /// <summary>What the donor received back for the gift and what it was worth.</summary>
    public bool Advantage { get; init; }

    /// <summary>The check box for a gift of property, with what was given.</summary>
    public bool Property { get; init; } = true;

    /// <summary>Who appraised a gift of property and their address, for a document that prints them.</summary>
    public bool Appraiser { get; init; }
}

/// <summary>A tax number a donor document prints for the donor, asked for on the customer window.</summary>
public sealed record DonorIdentifier(string Label, string Help, Func<string, bool>? IsValid = null, string? FormatError = null);

/// <summary>A yearly report of the year's gifts for the tax authority: its form name, a line on what it lists, its due date and its file, all by gift year.</summary>
public sealed record AuthorityReport(string Name, string Description, Func<int, DateTime> DueDate, Func<CompanyData, int, byte[]> Export, Func<int, string> FileName);

/// <summary>Everything a country's printed donor document needs.</summary>
public sealed record ReceiptPrint(CompanyData Data, ReceiptRow Row, int Year, ReceiptIssuer Issuer, DonationReceipt Receipt, string Language, ITranslationProvider T)
{
    /// <summary>The gifts' amounts in the company's currency, as the row worked them out.</summary>
    public NonprofitLedger Ledger { get; } = new(Data);

    public Customer Donor => Row.Donor;

    public IReadOnlyList<Revenue> Gifts => Row.Gifts;
}

/// <summary>What the app calls a country's donor document, already translated.</summary>
public sealed record DonorDocumentText
{
    /// <summary>The page's table title, such as "Donation receipts".</summary>
    public required string PageTitle { get; init; }

    /// <summary>The column with the document's number.</summary>
    public required string NumberHeader { get; init; }

    public required string AmountHeader { get; init; }

    public required string AdvantageHeader { get; init; }

    public required string EligibleHeader { get; init; }

    /// <summary>The stat card for documents already out, such as "Receipts issued".</summary>
    public required string IssuedLabel { get; init; }

    /// <summary>The stat card for documents waiting to go out.</summary>
    public required string ReadyLabel { get; init; }

    /// <summary>A sum under a stat card, with {0} for the amount, such as "{0} eligible".</summary>
    public required string AmountFormat { get; init; }

    /// <summary>The status chip of a row that is ready.</summary>
    public required string ReadyStatus { get; init; }

    /// <summary>The page's button that opens the Issue window.</summary>
    public required string IssueButton { get; init; }

    /// <summary>The Issue window's title, with {0} for the year.</summary>
    public required string IssueTitleFormat { get; init; }

    /// <summary>The Issue window's count, with {0} for how many.</summary>
    public required string IssueCountFormat { get; init; }

    /// <summary>The Issue window's total, such as "Eligible amount in total".</summary>
    public required string IssueTotalLabel { get; init; }

    /// <summary>The Issue window's button, with {0} for how many.</summary>
    public required string IssueConfirmFormat { get; init; }

    /// <summary>The note after issuing, with {0} for how many and {1} for the year.</summary>
    public required string IssuedNoticeFormat { get; init; }

    /// <summary>The Issue window's closing line on what each document carries.</summary>
    public required string RulesNote { get; init; }

    /// <summary>The line under a donor whose gifts for the year share one document.</summary>
    public required string AnnualKind { get; init; }

    /// <summary>The line under a donor who received something back for the gift.</summary>
    public required string AdvantageKind { get; init; }

    /// <summary>The gift card's check box for putting the gift on the donor's document.</summary>
    public required string GiftIncludeLabel { get; init; }

    public required string GiftAdvantageLabel { get; init; }

    public required string GiftAdvantageWhatLabel { get; init; }

    public required string GiftEligibleLabel { get; init; }

    /// <summary>What the gift card shows in place of an amount when no document may be issued.</summary>
    public required string NoneAllowed { get; init; }

    /// <summary>The save dialog's title.</summary>
    public required string SaveTitle { get; init; }

    /// <summary>Receipt wording, which every country starts from.</summary>
    public static DonorDocumentText Receipts(ITranslationProvider t) => new()
    {
        PageTitle = t.Translate("Donation receipts"),
        NumberHeader = t.Translate("Receipt"),
        AmountHeader = t.Translate("Amount"),
        AdvantageHeader = t.Translate("Advantage"),
        EligibleHeader = t.Translate("Eligible"),
        IssuedLabel = t.Translate("Receipts issued"),
        ReadyLabel = t.Translate("Ready to issue"),
        AmountFormat = t.Translate("{0} eligible"),
        ReadyStatus = t.Translate("Ready to issue"),
        IssueButton = t.Translate("Issue receipts"),
        IssueTitleFormat = t.Translate("Issue {0} receipts"),
        IssueCountFormat = t.Translate("{0} receipts"),
        IssueTotalLabel = t.Translate("Eligible amount in total"),
        IssueConfirmFormat = t.Translate("Issue {0} receipts"),
        IssuedNoticeFormat = t.Translate("{0} receipts issued for {1}."),
        RulesNote = t.Translate("Each receipt lists the donor's gifts and their total. A copy of every receipt is kept with your books."),
        AnnualKind = t.Translate("Annual receipt"),
        AdvantageKind = t.Translate("Received an advantage"),
        GiftIncludeLabel = t.Translate("Include it on the donor's receipt"),
        GiftAdvantageLabel = t.Translate("Advantage received"),
        GiftAdvantageWhatLabel = t.Translate("What the advantage was"),
        GiftEligibleLabel = t.Translate("Eligible amount"),
        NoneAllowed = t.Translate("No receipt"),
        SaveTitle = t.Translate("Save the receipt")
    };
}

/// <summary>How the year-end statement arranges its columns.</summary>
public enum StatementLayout
{
    /// <summary>A column for the general fund, the restricted funds and the endowment, and their total.</summary>
    ByFund,

    /// <summary>A column for net assets without and with donor restrictions, and their total, with expenses by function.</summary>
    ByNetAssetClass,

    /// <summary>The by-fund columns with expenditure by activity, raising funds apart from charitable activities, as the Charities SORP's activity basis has it.</summary>
    ByActivity
}

/// <summary>The year-end statement's title, layout and wording. The wording is used by the by-fund layout.</summary>
public sealed record StatementStyle
{
    public required string Title { get; init; }

    /// <summary>The statement's everyday name, short enough for the report list and the page heading.</summary>
    public required string ShortTitle { get; init; }

    public StatementLayout Layout { get; init; } = StatementLayout.ByFund;

    /// <summary>The by-fund layout's four headings: the general fund, restricted funds, endowment and total.</summary>
    public IReadOnlyList<string> Columns { get; init; } = ["General fund", "Restricted funds", "Endowment fund", "Total"];

    public string Income { get; init; } = "Income";

    public string TotalIncome { get; init; } = "Total income";

    public string Expenses { get; init; } = "Expenses";

    public string TotalExpenses { get; init; } = "Total expenses";

    public string Result { get; init; } = "Income less expenses";

    public string Opening { get; init; } = "Funds at the start of the year";

    public string Closing { get; init; } = "Funds at the end of the year";

    /// <summary>The line for income with no category.</summary>
    public string OtherIncome { get; init; } = "Other income";

    public string OtherExpenses { get; init; } = "Other expenses";

    /// <summary>The line for money moved between funds, shown when a transfer crosses from one column to another.</summary>
    public string Transfers { get; init; } = "Transfers between funds";

    /// <summary>The activity layout's line for gifts and grants, put ahead of the other income.</summary>
    public string Donations { get; init; } = "Donations and legacies";

    /// <summary>The activity layout's line for what fundraising cost, with its share of the running costs.</summary>
    public string RaisingFunds { get; init; } = "Raising funds";

    /// <summary>The activity layout's line for what the programs cost, with their share of the running costs.</summary>
    public string CharitableActivities { get; init; } = "Charitable activities";

    /// <summary>The activity layout's line after the transfers, or null to go straight to the closing balances.</summary>
    public string? NetMovement { get; init; }

    /// <summary>A heading above the opening and closing balances, or null for none.</summary>
    public string? Reconciliation { get; init; }

    /// <summary>The period line for a whole year, with {0} for its last day.</summary>
    public string YearEnded { get; init; } = "For the year ended {0}";

    /// <summary>The period line for any other span, with {0} and {1} for its first and last days.</summary>
    public string PeriodFromTo { get; init; } = "For the period from {0} to {1}";

    /// <summary>True to write dates as 31 December 2026, false for December 31, 2026.</summary>
    public bool DayFirst { get; init; }

    /// <summary>True to write dates in the company's date setting, for translated wording that English month names would not suit.</summary>
    public bool NumericDates { get; init; }
}

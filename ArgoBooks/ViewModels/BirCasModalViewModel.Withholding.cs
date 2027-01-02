using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class BirCasModalViewModel
{
    /// <summary>Adds the quarter's expanded withholding papers to the Reports tab, for a company that withholds from its suppliers.</summary>
    private void FillWithholdingReports(CompanyData data, DateTime quarter)
    {
        if (!BirWithholding.IsWithholdingAgent(data))
            return;
        var ewt = new BirWithholdingQuarter(data, quarter);
        string quarterName = $"{DateFormatService.QuarterName(quarter)} {quarter.Year}";
        DateTime certificates = PhBirDueDates.CertificatesDue(quarter);
        DateTime returnDue = PhBirDueDates.WithholdingReturnDue(quarter);
        bool any = ewt.Payees.Count > 0;

        for (int m = 0; m < 2; m++)
        {
            DateTime month = ewt.Month(m);
            DateTime due = PhBirDueDates.MonthlyRemittanceDue(month);
            string key = PhBirDueDates.RemittanceKey(month);
            DateTime? filed = PhBirDueDates.FiledOn(data, key);
            Reports.Add(new BirReportRow("BIR Form 0619-E, {0}".TranslateFormat($"{DateFormatService.MonthName(month)} {month.Year}"), "Due {0}".TranslateFormat(LongDate(due)),
                Filed(filed, "{0} withheld in the month, to pay with this form.".TranslateFormat(Money(ewt.TaxIn(m)))),
                filed == null && due < Today, null, null) { FiledCommand = FiledCommandFor(key, filed, month.AddMonths(1) <= Today) });
        }

        DateTime? certificatesFiled = PhBirDueDates.FiledOn(data, PhBirDueDates.CertificatesKey(quarter));
        Reports.Add(new BirReportRow("BIR Form 2307 for your suppliers, {0}".TranslateFormat(quarterName), "Due {0}".TranslateFormat(LongDate(certificates)),
            Filed(certificatesFiled, any
                ? "{0} payees · {1} withheld. Give each payee its certificate.".TranslateFormat(ewt.Payees.Count, Money(ewt.Tax))
                : "No tax was withheld from suppliers this quarter.".Translate()),
            any && certificatesFiled == null && certificates < Today, any ? "Print the 2307s".Translate() : null, any ? Print2307sCommand : null)
            { FiledCommand = any ? FiledCommandFor(PhBirDueDates.CertificatesKey(quarter), certificatesFiled, quarter.AddMonths(3) <= Today) : null });
        DateTime? returnFiled = PhBirDueDates.FiledOn(data, PhBirDueDates.WithholdingReturnKey(quarter));
        Reports.Add(new BirReportRow("BIR Form 1601-EQ, {0}".TranslateFormat(quarterName), "Due {0}".TranslateFormat(LongDate(returnDue)),
            Filed(returnFiled, "{0} withheld · {1} paid with the monthly 0619-E · {2} to pay with this return".TranslateFormat(Money(ewt.Tax), Money(ewt.TaxIn(0) + ewt.TaxIn(1)), Money(ewt.TaxIn(2)))),
            returnFiled == null && returnDue < Today, "Print for eBIRForms".Translate(), Print1601EqCommand)
            { FiledCommand = FiledCommandFor(PhBirDueDates.WithholdingReturnKey(quarter), returnFiled, quarter.AddMonths(3) <= Today) });
        Reports.Add(new BirReportRow("Quarterly Alphalist of Payees, {0}".TranslateFormat(quarterName), "Due {0}".TranslateFormat(LongDate(returnDue)),
            "{0} payees on {1} monthly lines. It goes with the 1601-EQ as three .dat files.".TranslateFormat(ewt.Payees.Count, AlphalistLines(ewt)),
            returnDue < Today, "Save the .dat files".Translate(), SaveAlphalistCommand));
    }

    private string Filed(DateTime? filed, string detail) => filed is { } on ? "Recorded as filed on {0}.".TranslateFormat(LongDate(on)) : detail;

    /// <summary>Records the form as filed, which is what marks its due date done, once its period is over and until it is recorded.</summary>
    private IRelayCommand? FiledCommandFor(string key, DateTime? filed, bool periodOver) =>
        filed != null || !periodOver
            ? null
            : new RelayCommand(() => Change("Recorded as filed.".Translate(), ph =>
            {
                ph.FiledWithholding.RemoveAll(f => f.Key == key);
                ph.FiledWithholding.Add(new Core.Models.Philippines.BirFiledForm { Key = key, FiledOn = Today });
            }));

    private static int AlphalistLines(BirWithholdingQuarter ewt) =>
        ewt.Payments.Select(p => (p.SupplierId, p.Atc, p.Rate, p.Date.Month)).Distinct().Count();

    [RelayCommand]
    private async Task Print2307sAsync()
    {
        if (Data is not { } data)
            return;
        var ewt = new BirWithholdingQuarter(data, LastQuarter);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the BIR Form 2307s".Translate(), $"BIR Form 2307 {ewt.From:yyyy-MM}.pdf",
            () => BirWithholdingDocuments.Certificates2307(data, ewt, ewt.Payees, Header(data)), "Bir.Form2307") ?? string.Empty;
    }

    [RelayCommand]
    private async Task Print1601EqAsync()
    {
        if (Data is not { } data)
            return;
        var ewt = new BirWithholdingQuarter(data, LastQuarter);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the 1601-EQ".Translate(), $"BIR Form 1601-EQ {ewt.From:yyyy-MM}.pdf",
            () => BirWithholdingDocuments.Return1601EqPdf(data, ewt, Header(data), PhBirDueDates.WithholdingReturnDue(ewt.From)), "Bir.Form1601Eq") ?? string.Empty;
    }

    [RelayCommand]
    private async Task SaveAlphalistAsync()
    {
        if (Data is not { } data)
            return;
        var ewt = new BirWithholdingQuarter(data, LastQuarter);
        if (BirAlphalist.Problems(data, ewt) is { Count: > 0 } problems)
        {
            StatusMessage = ProblemText(problems);
            return;
        }

        StatusMessage = await BirDatFiles.SaveAsync("Choose a folder for the alphalist files".Translate(), BirAlphalist.Files(data, ewt),
            (count, folder) => "Saved {0} files in {1}. Check them with BIR's Alphalist Data Entry module, then email them to esubmission@bir.gov.ph with the 1601-EQ.".TranslateFormat(count, folder),
            "Bir.Alphalist") ?? string.Empty;
    }

    /// <summary>Writes the quarter's Summary List of Sales and Purchases as RELIEF's .dat files.</summary>
    private async Task SaveReliefAsync()
    {
        if (Data is not { } data)
            return;
        DateTime quarter = LastQuarter;
        if (BirRelief.Problems(data, quarter) is { Count: > 0 } problems)
        {
            StatusMessage = ProblemText(problems);
            return;
        }

        IReadOnlyList<BirDatFile> files = BirRelief.Files(data, quarter);
        if (files.Count == 0)
        {
            StatusMessage = "There were no sales or purchases this quarter, so there is nothing to save.".Translate();
            return;
        }

        StatusMessage = await BirDatFiles.SaveAsync("Choose a folder for the RELIEF files".Translate(), files,
            (count, folder) => "Saved {0} files in {1}. Check them with BIR's RELIEF validation module before you submit them.".TranslateFormat(count, folder),
            "Bir.Relief") ?? string.Empty;
    }

    /// <summary>What to fill in before a data file can be made, naming the first record and counting the rest.</summary>
    private static string ProblemText(IReadOnlyList<BirDatProblem> problems)
    {
        BirDatProblem first = problems[0];
        string text = first.Kind switch
        {
            "company-tin" => "Add the company's TIN on the Registration tab first.".Translate(),
            "company-rdo" => "Add the company's RDO code on the Registration tab first.".Translate(),
            "seller-tin" => "Add the TIN of {0} in the supplier window. RELIEF needs every seller's TIN.".TranslateFormat(first.Name),
            "seller-address" => "Add the address of {0} in the supplier window. RELIEF needs every seller's address.".TranslateFormat(first.Name),
            "payee-tin" => "Add the TIN of {0} in the supplier window. The alphalist needs every payee's TIN.".TranslateFormat(first.Name),
            _ => "Add the first name of {0} in the supplier window. The alphalist lists a person by name.".TranslateFormat(first.Name),
        };
        return problems.Count == 1 ? text : text + " " + "{0} more to fix after that.".TranslateFormat(problems.Count - 1);
    }
}

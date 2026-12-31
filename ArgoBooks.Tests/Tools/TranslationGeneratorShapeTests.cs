using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Translations;
using Xunit;

namespace ArgoBooks.Tests.Tools;

/// <summary>Checks which ways of handing text to the translator the translation tool finds in C# code and in the income tax rules.</summary>
public class TranslationGeneratorShapeTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root was not found above the test assembly.");
    }

    private static List<string> Collect(string source, string filePath = "ArgoBooks/ViewModels/SampleViewModel.cs")
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        new TranslationGenerator("").CollectFromCsSource(filePath, source, strings);
        return strings.Values.ToList();
    }

    private static List<string> CollectFile(params string[] relativePath)
    {
        string path = Path.Combine([RepoRoot(), .. relativePath]);
        return Collect(File.ReadAllText(path), path);
    }

    [Fact]
    public void ADueTextIsCollected()
    {
        List<string> found = Collect("""
            problems.Add(new DueText("Some amounts are waiting for an exchange rate."));
            notes.Add(new DueText(
                "{0} more sales to consumers in other states are in table 5 too.", count));
            var name = new DueText(entry?.Name ?? code);
            """);

        Assert.Contains("Some amounts are waiting for an exchange rate.", found);
        Assert.Contains("{0} more sales to consumers in other states are in table 5 too.", found);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void AGstReturnLineLabelIsCollectedAfterALiteralOrAConstantKey()
    {
        List<string> found = Collect("""
            lines.Add(new GstReturnLine("owed.igst", "IGST on credit taken back", ret.OwedOnCredit.Igst));
            lines.Add(new GstReturnLine(CashLeftKey, "PMT-06 payments left for later returns", left));
            lines.AddRange(ret.Documents.Select(d => new GstReturnLine(d.Key, d.Number, d.Tax)));
            """);

        Assert.Contains("IGST on credit taken back", found);
        Assert.Contains("PMT-06 payments left for later returns", found);
        Assert.DoesNotContain("owed.igst", found);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void BothBranchesOfAConditionalInParenthesesAreCollected()
    {
        List<string> found = Collect("""
            Title = (isPayment ? "Pay {0}" : "File {0}").TranslateFormat(name);
            App.AddNotification((note.Kind == IndiaDocumentKind.DebitNote ? "Debit note saved" : "Credit note saved").Translate(), text);
            """);

        Assert.Contains("Pay {0}", found);
        Assert.Contains("File {0}", found);
        Assert.Contains("Debit note saved", found);
        Assert.Contains("Credit note saved", found);
    }

    [Fact]
    public void AConditionalOverSeveralLinesAndANestedOneAreCollected()
    {
        List<string> found = Collect("""
            Subtitle = (ret.IsIff
                    ? "Optional sales to businesses. Due {0}."
                    : "Sales return. Due {0}.")
                .TranslateFormat(due);
            NextStepsTitle = (plan.IsIff ? "Enter these in your next IFF:"
                : HasSteps ? "These go in your next GSTR-1 instead:" : "Enter these in your next GSTR-1:").Translate();
            yield return (taxable < 0 || (taxable == 0 && tax.Total < 0)
                    ? "In {0}, take {1} off."
                    : "In {0}, add {1}.")
                .TranslateFormat(month, amount);
            """);

        Assert.Contains("Optional sales to businesses. Due {0}.", found);
        Assert.Contains("Sales return. Due {0}.", found);
        Assert.Contains("Enter these in your next IFF:", found);
        Assert.Contains("These go in your next GSTR-1 instead:", found);
        Assert.Contains("Enter these in your next GSTR-1:", found);
        Assert.Contains("In {0}, take {1} off.", found);
        Assert.Contains("In {0}, add {1}.", found);
    }

    [Fact]
    public void EachArmOfASwitchInParenthesesIsCollected()
    {
        List<string> found = Collect("""
            Intro = ((plan.Copy.ReturnId, plan.IsIff) switch
            {
                (Gstr1Amendments.Gstr1AId, _) => "GSTR-1A was filed on {0}. These records have changed since.",
                ({ Length: > 0 }, true) when code == "P" => "The IFF was filed on {0}.",
                _ => periodEnd >= limitFrom ? "Sales over 1 lakh" : "Sales over 2.5 lakh"
            }).TranslateFormat(date);
            """);

        Assert.Contains("GSTR-1A was filed on {0}. These records have changed since.", found);
        Assert.Contains("The IFF was filed on {0}.", found);
        Assert.Contains("Sales over 1 lakh", found);
        Assert.Contains("Sales over 2.5 lakh", found);
        Assert.DoesNotContain("P", found);
    }

    [Fact]
    public void TextThatIsOnlyPartOfWhatGetsTranslatedIsNotCollected()
    {
        List<string> found = Collect("""
            var a = Format(paid ? "paid" : "due").Translate();
            var b = (paid ? "Paid " + name : "Due").Translate();
            var c = (code == "P" ? Label("inner") : other).Translate();
            var d = (paid ? $"Paid {name}" : @"Due").Translate();
            var e = paid ? "Not translated" : "Also not translated";
            """);

        Assert.Equal(["Due"], found);
    }

    [Fact]
    public void QuotesAndCommentsInsideAConditionalDoNotHideItsBranches()
    {
        List<string> found = Collect("""
            var quote = '"'; // a "quoted" word and an apostrophe's end
            /* "not code" */
            Label = (open ? "Close the \"draft\"" : $"{(x ? "a" : "b")} opened").Translate();
            Other = (open ? "Open" : "Shut").Translate();
            """);

        Assert.Contains("Close the \"draft\"", found);
        Assert.Contains("Open", found);
        Assert.Contains("Shut", found);
        Assert.DoesNotContain("a", found);
    }

    [Fact]
    public void ALabelWithEscapedQuotesIsCollectedWhole()
    {
        List<string> found = Collect("""
            Row("6", t.Translate("Income chargeable under the head \"Salaries\""), money);
            Note = "Makes {1} an \"excluded employee\" under paragraph 2(f)(i).".TranslateFormat(ceiling, name);
            Shown = "Use \"Save As\" instead.".Translate();
            """);

        Assert.Contains("Income chargeable under the head \"Salaries\"", found);
        Assert.Contains("Makes {1} an \"excluded employee\" under paragraph 2(f)(i).", found);
        Assert.Contains("Use \"Save As\" instead.", found);
        Assert.DoesNotContain(found, text => text.EndsWith('\\') || text.StartsWith(". ", StringComparison.Ordinal));
    }

    [Fact]
    public void IncomeTaxLineNamesAndPaymentInstructionsAreCollected()
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        new TranslationGenerator("").CollectFromIncomeTaxRules("""
            {
              "years": [ { "taxYear": "2026-27", "challan": "Pay with challan 280N for {0}." } ],
              "forms": [ { "form": "ITR-4", "lines": [ { "code": "INbizCash", "number": "E1b", "name": "Turnover in cash" } ] } ],
              "sources": [ "https://example.org (not a label)" ]
            }
            """, strings);

        Assert.Equal(["Pay with challan 280N for {0}.", "Turnover in cash"], strings.Values.Order().ToList());
    }

    [Fact]
    public void EveryLineNameInIndiasIncomeTaxRulesIsCollected()
    {
        string json = File.ReadAllText(Path.Combine(RepoRoot(), "ArgoBooks.Core", "Resources", "IncomeTax", "india.json"));
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        new TranslationGenerator("").CollectFromIncomeTaxRules(json, strings);

        Assert.Contains("Turnover by bank, UPI, card or cheque", strings.Values);
        Assert.Contains("Sundry debtors", strings.Values);
        Assert.Contains("Cash in hand", strings.Values);
        Assert.True(strings.Count > 60, $"Only {strings.Count} names and instructions were collected from india.json.");
    }

    [Fact]
    public void ThePayrollRatesCoversNotesAreCollectedButNotTheReturnPeriods()
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        new TranslationGenerator("").CollectFromPayrollRates("""
            {
              "covers": "Shops, offices and other commercial establishments",
              "sources": [ { "covers": "EDLI at 0.5% and the PF admin charge at 0.5%, at least ₹500 a month", "url": "https://example.org" } ],
              "due": [ { "covers": "TaxYear", "day": 30 } ]
            }
            """, strings);

        Assert.Equal(["EDLI at 0.5% and the PF admin charge at 0.5%, at least ₹500 a month", "Shops, offices and other commercial establishments"],
            strings.Values.Order().ToList());
    }

    [Fact]
    public void EveryCoversNoteInTheIndiaPayrollEditionsIsCollected()
    {
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var generator = new TranslationGenerator("");
        foreach (string file in Directory.GetFiles(Path.Combine(RepoRoot(), "tools", "ArgoBooks.IndiaPayrollRates", "Editions"), "*.json", SearchOption.AllDirectories))
            generator.CollectFromPayrollRates(File.ReadAllText(file), strings);

        Assert.Contains("PF wage ceiling of ₹25,000 a month from 17 September 2026 (S.O. 5109(E))", strings.Values);
        Assert.Contains("Shops, offices and other commercial establishments", strings.Values);
        Assert.DoesNotContain("TaxYear", strings.Values);
        Assert.True(strings.Count > 30, $"Only {strings.Count} covers notes were collected from the payroll editions.");
    }

    [Fact]
    public void TheIndiaScreensHandTheirTextToTheTranslatorInWaysTheToolFinds()
    {
        List<string> dueDates = CollectFile("ArgoBooks.Core", "Services", "DueDates", "GstDueDates.cs");
        List<string> gstr1 = CollectFile("ArgoBooks.Core", "Services", "India", "Gstr1.cs");
        List<string> gstr3b = CollectFile("ArgoBooks.Core", "Services", "India", "Gstr3b.cs");
        List<string> matching = CollectFile("ArgoBooks", "ViewModels", "PurchaseMatchingViewModel.cs");
        List<string> employee = CollectFile("ArgoBooks", "ViewModels", "IndiaEmployeeModalViewModel.cs");
        List<string> payRun = CollectFile("ArgoBooks", "ViewModels", "IndiaPayRunModalViewModel.Review.cs");
        List<string> gstReturns = CollectFile("ArgoBooks", "ViewModels", "GstReturnsPageViewModel.cs");
        List<string> components = CollectFile("ArgoBooks.Core", "Models", "Payroll", "India", "IndiaPayrollSetup.cs");
        List<string> sections = CollectFile("ArgoBooks.Core", "Services", "TaxReturn", "India", "IndiaIncomeTax.cs");

        Assert.Contains("PMT-06: monthly GST payment", dueDates);
        Assert.Contains("{0} to {1} is over ₹2.5 lakh and to another state, so it's in table 5.", gstr1);
        Assert.Contains("PMT-06 payments left for later returns", gstr3b);
        Assert.Contains("Ask supplier", matching);
        Assert.Contains("Keep mine on {0}", matching);
        Assert.Contains("Salary for the year", employee);
        Assert.Contains("Limit {0} with PF", employee);
        Assert.Contains("Extra PF she chooses to pay (VPF)", employee);
        Assert.Contains("{0} is a manager, so the Labour Welfare Fund doesn't cover them.", payRun);
        Assert.Contains("GST Returns", gstReturns);
        Assert.Contains("Dearness allowance", components);
        Assert.Contains("Trading account", sections);
        Assert.Contains("Business income (presumptive, section 44AD)", sections);
    }

    [Fact]
    public void ThePayrollDatesHandTheirShortMonthAndDayNamesToTheTranslator()
    {
        List<string> text = CollectFile("ArgoBooks", "ViewModels", "PayrollDateText.cs");

        Assert.Contains("Jan", text);
        Assert.Contains("May (short month)", text);
        Assert.Contains("Sep", text);
        Assert.Contains("Dec", text);
        Assert.Contains("Sun", text);
        Assert.Contains("Thu", text);
    }

    [Fact]
    public void TheSouthAfricanPayRefusalsAreCollected()
    {
        List<string> refusals = CollectFile("ArgoBooks.Core", "Services", "Payroll", "Za", "ZaPayNotes.cs");
        List<string> taxYear = CollectFile("ArgoBooks.Core", "Services", "Payroll", "Za", "ZaTaxYear.cs");

        Assert.Contains(ZaPayRefusals.NoKilometreRate, refusals);
        Assert.Contains(ZaPayRefusals.NoCompanyCarRates, refusals);
        Assert.Contains(ZaPayRefusals.NoFirstFortnightlyPayDay, refusals);
        Assert.Contains(ZaPayRefusals.TwiceMonthly, taxYear);
    }
}

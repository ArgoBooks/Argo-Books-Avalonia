using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>Tests that turn the Singapore and Philippines switch run one at a time, because every test in the run reads it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class BirWithholdingReleaseCollection
{
    public const string Name = "BirWithholdingRelease";
}

/// <summary>Sets the Singapore and Philippines switch for one test and puts back what it was when disposed.</summary>
internal sealed class BirReleaseScope : IDisposable
{
    private readonly bool _ready = SgPhRelease.Ready;

    public BirReleaseScope(bool ready) => SgPhRelease.Ready = ready;

    public void Dispose() => SgPhRelease.Ready = _ready;
}

/// <summary>A Makati design studio that withholds 5% from its landlord's rent and from a freelance illustrator, October to December 2026.</summary>
internal static class BirStudio
{
    public static CompanyData Make()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Amorsolo Creative Studio, Inc.";
        company.Country = "Philippines";
        company.Address = "Unit 1204, 117 Dela Rosa Street, Legaspi Village";
        company.City = "Makati City";
        company.PostalCode = "1229";
        company.Philippines = new CompanyPhilippines { Tin = "008456219", BranchCode = "00000", Rdo = "50" };

        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-1", Name = "Legaspi Towers Leasing Corp.", TaxNumber = "002-318-774-00000",
            Address = new Address { Street = "117 Dela Rosa Street", City = "Makati City", ZipCode = "1226", Country = "Philippines" },
            Philippines = new SupplierPhilippines { Withholds = true, Atc = "WC100" }
        });
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-2", Name = "Bea Lorenzo", TaxNumber = "318-220-145-00000",
            Address = new Address { Street = "14 Kalayaan Avenue", City = "Quezon City", Country = "Philippines" },
            Philippines = new SupplierPhilippines { Withholds = true, Atc = "WI010", LastName = "Lorenzo", FirstName = "Bea", MiddleName = "Manalo" }
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Carlo Reyes", CompanyName = "Bantayan Land Corporation", TaxNumber = "000-153-790-00000",
            Address = new Address { Street = "32nd Street corner 5th Avenue, Bonifacio Global City", City = "Taguig City", ZipCode = "1634", Country = "Philippines" }
        });

        foreach (int month in new[] { 10, 11, 12 })
            Bill(data, $"RENT-{month}", "SUP-1", new DateTime(2026, month, 5), 95_200m, 10_200m);
        Bill(data, "FREE-10", "SUP-2", new DateTime(2026, 10, 25), 35_000m, 0m);
        Bill(data, "FREE-12", "SUP-2", new DateTime(2026, 12, 25), 35_000m, 0m);
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1", InvoiceNumber = "SI-000129", CustomerId = "CUS-1", IssueDate = new DateTime(2026, 10, 3), Total = 201_600m, TaxAmount = 21_600m,
            Status = InvoiceStatus.Sent, OriginalCurrency = "PHP"
        });
        return data;
    }

    private static void Bill(CompanyData data, string id, string supplierId, DateTime date, decimal total, decimal vat)
    {
        var expense = new Expense
        {
            Id = id, ReferenceNumber = id, SupplierId = supplierId, Date = date, Total = total, TaxAmount = vat, Amount = total - vat, Description = "Bill",
            OriginalCurrency = "PHP"
        };
        expense.BirEwt = BirWithholding.On(data, expense);
        data.Expenses.Add(expense);
    }
}

/// <summary>Expanded withholding tax for a Philippine company: the ATC table, the tax on each bill, the books, the 1601-EQ, the due dates and the alphalist and RELIEF files.</summary>
[Collection(BirWithholdingReleaseCollection.Name)]
public class BirWithholdingTests
{
    private static readonly DateTime Quarter = new(2026, 10, 1);

    [Fact(DisplayName = "The ATC table pairs each rate with its code, the lower rate for the smaller payee")]
    public void AtcTable_HasBirRates()
    {
        Assert.Equal(5m, BirAtcs.Find("WC100")!.Rate);
        Assert.Equal(2m, BirAtcs.Find("wc120")!.Rate);
        Assert.Equal((5m, 10m, 10m, 15m), (BirAtcs.Find("WI010")!.Rate, BirAtcs.Find("WI011")!.Rate, BirAtcs.Find("WC010")!.Rate, BirAtcs.Find("WC011")!.Rate));
        Assert.Equal((5m, 10m), (BirAtcs.Find("WI151")!.Rate, BirAtcs.Find("WI150")!.Rate));
        Assert.Equal((5m, 10m, 10m, 15m), (BirAtcs.Find("WI139")!.Rate, BirAtcs.Find("WI140")!.Rate, BirAtcs.Find("WC139")!.Rate, BirAtcs.Find("WC140")!.Rate));
        Assert.True(BirAtcs.Find("WI010")!.IsIndividual);
        Assert.False(BirAtcs.Find("WC100")!.IsIndividual);
        Assert.Null(BirAtcs.Find("WC090"));
        Assert.Equal(BirAtcs.All.Count, BirAtcs.All.Select(a => a.Code).Distinct().Count());
    }

    [Fact(DisplayName = "The tax is the rate on the bill before VAT, to the centavo")]
    public void Work_TakesRateOnAmountBeforeVat()
    {
        var rent = BirWithholding.Work(BirAtcs.Find("WC100")!, 95_200m, 10_200m);
        Assert.Equal((85_000m, 4_250m), (rent.Base, rent.Tax));
        Assert.Equal(289.00m, BirWithholding.Work(BirAtcs.Find("WC120")!, 16_184m, 1_734m).Tax);
        Assert.Equal(24.70m, BirWithholding.Work(BirAtcs.Find("WC120")!, 1_234.75m, 0m).Tax);
        Assert.Equal(24.69m, BirWithholding.Work(BirAtcs.Find("WC120")!, 1_234.56m, 0m).Tax);
    }

    [Fact(DisplayName = "With the switch off nothing is withheld and no withholding dates show")]
    public void SwitchOff_HidesEverything()
    {
        CompanyData data;
        using (new BirReleaseScope(true))
            data = BirStudio.Make();
        using var off = new BirReleaseScope(false);

        Assert.False(BirWithholding.IsWithholdingAgent(data));
        Assert.Null(BirWithholding.On(data, data.Expenses[0]));
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-PH", Country = "PH", AgencyId = PhBirDueDates.AgencyId, IsHome = true, Frequency = SalesTaxFrequency.Quarterly });
        var provider = new PhBirDueDates();
        Assert.Empty(provider.KindsFor(data));
        Assert.Empty(provider.DueDates(new DueDateQuery(data, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31))));
    }

    [Fact(DisplayName = "Each bill records the tax kept back, and the disbursements journal pays the supplier the rest")]
    public void Books_ShowWithholdingPayable()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        Assert.Equal(new BirExpenseWithholding { Atc = "WC100", Rate = 5m, Base = 85_000m, Tax = 4_250m }, data.Expenses[0].BirEwt);
        Assert.Equal(1_750m, data.Expenses.Single(e => e.Id == "FREE-10").BirEwt!.Tax);

        var books = new BirBooks(data, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));
        var rent = books.Disbursements.Single(d => d.Reference == "RENT-12");
        Assert.Equal((90_950m, 85_000m, 10_200m, 4_250m), (rent.Cash, rent.Expense, rent.InputTax, rent.Withheld));

        var entry = books.Entries.Single(e => e.Reference == "RENT-12");
        Assert.Equal(entry.Postings.Sum(p => p.Debit), entry.Postings.Sum(p => p.Credit));
        Assert.Equal(4_250m, entry.Postings.Single(p => p.Account == BirBooks.WithholdingPayable).Credit);
        Assert.Equal(90_950m, entry.Postings.Single(p => p.Account.Code == BirBooks.Cash.Code).Credit);

        var sheet = BirDocuments.Sheet(books, BirBook.CashDisbursementsJournal);
        Assert.Contains(sheet.Columns, c => c.Heading.StartsWith("Withholding Tax Payable", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "The quarter gathers each payee's months for the 2307 and each ATC for the 1601-EQ")]
    public void Quarter_GathersPayeesAndAtcs()
    {
        using var on = new BirReleaseScope(true);
        var quarter = new BirWithholdingQuarter(BirStudio.Make(), new DateTime(2026, 11, 15));

        Assert.Equal((Quarter, new DateTime(2026, 12, 31)), (quarter.From, quarter.To));
        Assert.Equal(16_250m, quarter.Tax);
        Assert.Equal((6_000m, 4_250m, 6_000m), (quarter.TaxIn(0), quarter.TaxIn(1), quarter.TaxIn(2)));
        Assert.Equal(["Legaspi Towers Leasing Corp.", "Lorenzo, Bea Manalo"], quarter.Payees.Select(p => p.Payee.Name));
        var bea = quarter.Payees[1].Lines.Single();
        Assert.Equal(("WI010", 35_000m, 0m, 35_000m, 70_000m, 3_500m), (bea.Atc, bea.Month1, bea.Month2, bea.Month3, bea.Total, bea.Tax));
        Assert.Equal("318-220-145-00000", quarter.Payees[1].Payee.TinText);
        Assert.Equal([new BirAtcQuarter("WC100", 5m, 255_000m, 12_750m), new BirAtcQuarter("WI010", 5m, 70_000m, 3_500m)], quarter.Atcs);
    }

    [Fact(DisplayName = "The 1601-EQ takes the first two months' 0619-E remittances off the quarter's tax")]
    public void Return1601Eq_WorksOutTaxStillDue()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        var form = BirWithholdingDocuments.Return1601Eq(data, new BirWithholdingQuarter(data, Quarter));

        Assert.Equal(("2026", "4th", "008-456-219-00000", "050"), (form.ValueOf("1"), form.ValueOf("2"), form.ValueOf("6"), form.ValueOf("7")));
        Assert.Equal(["13", "14"], form.AtcLines.Select(l => l.Number));
        Assert.Equal(("16,250.00", "6,000.00", "4,250.00", "10,250.00", "6,000.00", "6,000.00"),
            (form.ValueOf("19"), form.ValueOf("20"), form.ValueOf("21"), form.ValueOf("25"), form.ValueOf("26"), form.ValueOf("31")));
        Assert.NotEmpty(BirWithholdingDocuments.Return1601EqPdf(data, new BirWithholdingQuarter(data, Quarter), BirHeader.For(data, "Jun", new DateTime(2027, 1, 1), "2.0"), new DateTime(2027, 1, 31)));
    }

    [Fact(DisplayName = "The 2307s print one page for each payee")]
    public void Certificates2307_OnePagePerPayee()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        var quarter = new BirWithholdingQuarter(data, Quarter);
        byte[] pdf = BirWithholdingDocuments.Certificates2307(data, quarter, quarter.Payees, BirHeader.For(data, "Jun", new DateTime(2027, 1, 1), "2.0"));
        string text = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page[^s]").Count);
    }

    [Fact(DisplayName = "The withholding dates: 0619-E on the 10th, the 2307s 20 days after the quarter, the 1601-EQ at the month end")]
    public void DueDates_FollowRr11_2018()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        var items = new PhBirDueDates().DueDates(new DueDateQuery(data, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31))).ToDictionary(i => i.Id);

        Assert.Equal((new DateTime(2026, 11, 10), 6_000m), (items["bir-ph:ewt-0619e:2026-10"].Date, items["bir-ph:ewt-0619e:2026-10"].Amount));
        Assert.Equal((new DateTime(2026, 12, 10), 4_250m), (items["bir-ph:ewt-0619e:2026-11"].Date, items["bir-ph:ewt-0619e:2026-11"].Amount));
        Assert.Equal(new DateTime(2027, 1, 20), items["bir-ph:ewt-2307:2026-10"].Date);
        Assert.Equal((new DateTime(2027, 1, 31), 6_000m), (items["bir-ph:ewt-1601eq:2026-10"].Date, items["bir-ph:ewt-1601eq:2026-10"].Amount));
        Assert.Equal(new DateTime(2027, 4, 30), PhBirDueDates.WithholdingReturnDue(new DateTime(2027, 1, 1)));
        Assert.Equal(new DateTime(2027, 4, 20), PhBirDueDates.CertificatesDue(new DateTime(2027, 1, 1)));
        Assert.Equal((new DateTime(2027, 2, 10), false), (items["bir-ph:ewt-0619e:2027-01"].Date, items["bir-ph:ewt-0619e:2027-01"].IsReady));
        Assert.DoesNotContain("bir-ph:ewt-0619e:2027-03", items.Keys);
    }

    [Fact(DisplayName = "A 0619-E, 2307 or 1601-EQ stays to do after its last day until the owner records it as filed")]
    public void DueDates_StayOpenUntilRecordedFiled()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        DueDateItem Item(string id) => new PhBirDueDates().DueDates(new DueDateQuery(data, new DateTime(2027, 2, 15), new DateTime(2027, 12, 31))).Single(i => i.Id == id);

        Assert.Null(Item("bir-ph:ewt-0619e:2026-10").DoneOn);
        Assert.Null(Item("bir-ph:ewt-1601eq:2026-10").DoneOn);
        data.Settings.Company.Philippines!.FiledWithholding.Add(new BirFiledForm { Key = PhBirDueDates.RemittanceKey(new DateTime(2026, 10, 1)), FiledOn = new DateTime(2026, 11, 9) });

        Assert.Equal(new DateTime(2026, 11, 9), Item("bir-ph:ewt-0619e:2026-10").DoneOn);
        Assert.Null(Item("bir-ph:ewt-2307:2026-10").DoneOn);
    }

    [Fact(DisplayName = "The alphalist of payees: one .dat file a month, with header, a D1 line for each payee and ATC, and the totals")]
    public void Alphalist_WritesBirLayout()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        var quarter = new BirWithholdingQuarter(data, Quarter);
        Assert.Empty(BirAlphalist.Problems(data, quarter));
        var files = BirAlphalist.Files(data, quarter);

        Assert.Equal(["00845621900001020261601EQ.DAT", "00845621900001120261601EQ.DAT", "00845621900001220261601EQ.DAT"], files.Select(f => f.Name));
        Assert.Equal(
        [
            "HQAP,H1601EQ,008456219,0000,\"AMORSOLO CREATIVE STUDIO INC.\",10/2026,050",
            "D1,1601EQ,1,002318774,0000,\"LEGASPI TOWERS LEASING CORP.\",,,,10/2026,WC100,5.00,85000.00,4250.00",
            "D1,1601EQ,2,318220145,0000,,\"LORENZO\",\"BEA\",\"MANALO\",10/2026,WI010,5.00,35000.00,1750.00",
            "C1,1601EQ,008456219,0000,10/2026,120000.00,6000.00",
        ], files[0].Lines);
        Assert.Equal("C1,1601EQ,008456219,0000,11/2026,85000.00,4250.00", files[1].Lines[^1]);
        Assert.EndsWith("\r\n", files[0].Text, StringComparison.Ordinal);

        data.Suppliers[1].TaxNumber = string.Empty;
        Assert.Equal(new BirDatProblem("payee-tin", "Lorenzo, Bea Manalo"), Assert.Single(BirAlphalist.Problems(data, new BirWithholdingQuarter(data, Quarter))));
    }

    [Fact(DisplayName = "RELIEF: a sales and a purchases file a month, named TIN, S or P and the month, with the header totals and a line for each buyer or seller")]
    public void Relief_WritesBirLayout()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        Assert.Empty(BirRelief.Problems(data, Quarter));
        var files = BirRelief.Files(data, Quarter).ToDictionary(f => f.Name);

        Assert.Equal(["008456219S102026.DAT", "008456219P102026.DAT", "008456219P112026.DAT", "008456219P122026.DAT"], files.Keys);
        Assert.Equal(
        [
            "H,S,\"008456219\",\"AMORSOLO CREATIVE STUDIO INC.\",\"\",\"\",\"\",\"\",\"UNIT 1204 117 DELA ROSA STREET\",\"MAKATI CITY 1229\",0.00,0.00,180000.00,21600.00,050,10/31/2026,12",
            "D,S,\"000153790\",\"BANTAYAN LAND CORPORATION\",,,,\"32ND STREET CORNER 5TH AVENUE\",\"TAGUIG CITY 1634\",0,0,180000.00,21600.00,008456219,10/31/2026",
        ], files["008456219S102026.DAT"].Lines);
        Assert.Equal(
        [
            "H,P,\"008456219\",\"AMORSOLO CREATIVE STUDIO INC.\",\"\",\"\",\"\",\"\",\"UNIT 1204 117 DELA ROSA STREET\",\"MAKATI CITY 1229\",35000.00,0.00,85000.00,0.00,0.00,10200.00,10200.00,0.00,050,10/31/2026,12",
            "D,P,\"318220145\",,\"LORENZO\",\"BEA\",\"MANALO\",\"14 KALAYAAN AVENUE\",\"QUEZON CITY\",35000.00,0,0,0,0,0,008456219,10/31/2026",
            "D,P,\"002318774\",\"LEGASPI TOWERS LEASING CORP.\",,,,\"117 DELA ROSA STREET\",\"MAKATI CITY 1226\",0,0,85000.00,0,0,10200.00,008456219,10/31/2026",
        ], files["008456219P102026.DAT"].Lines);
    }

    [Fact(DisplayName = "RELIEF needs the company's TIN and every seller's TIN and address first")]
    public void Relief_ListsWhatIsMissing()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        data.Suppliers[0].Address = new Address();
        data.Suppliers[1].TaxNumber = string.Empty;
        data.Settings.Company.Philippines!.Tin = null;

        Assert.Equal(
            [new BirDatProblem("company-tin", "Amorsolo Creative Studio, Inc."), new BirDatProblem("seller-address", "Legaspi Towers Leasing Corp."), new BirDatProblem("seller-tin", "Bea Lorenzo")],
            BirRelief.Problems(data, Quarter));
    }

    [Fact(DisplayName = "Names lose the characters BIR's modules refuse, keep Ñ and fit the field")]
    public void Clean_MatchesModuleRules()
    {
        Assert.Equal("PEÑA AND SONS INC.", BirDat.Clean("Peña & Sons, Inc.", 50));
        Assert.Equal("JOSE MARIA", BirDat.Clean("José \"Maria\"", 50));
        Assert.Equal("ABCDE", BirDat.Clean("abcdefgh", 5));
    }

    [Fact(DisplayName = "A supplier's withholding and each bill's tax survive saving and reloading the company file")]
    public void Json_RoundTrips()
    {
        using var on = new BirReleaseScope(true);
        var data = BirStudio.Make();
        var options = new System.Text.Json.JsonSerializerOptions();
        var supplier = System.Text.Json.JsonSerializer.Deserialize<Supplier>(System.Text.Json.JsonSerializer.Serialize(data.Suppliers[1], options), options)!;
        var bill = System.Text.Json.JsonSerializer.Deserialize<Expense>(System.Text.Json.JsonSerializer.Serialize(data.Expenses[0], options), options)!;

        Assert.Equal(data.Suppliers[1].Philippines, supplier.Philippines);
        Assert.Equal(data.Expenses[0].BirEwt, bill.BirEwt);
        Assert.DoesNotContain("philippines", System.Text.Json.JsonSerializer.Serialize(new Supplier(), options), StringComparison.Ordinal);
    }
}

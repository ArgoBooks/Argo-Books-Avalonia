using System.Globalization;
using System.IO.Compression;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>December 2026's GSTR-2B for the sample shop in Pune (India design, section 3, S18 and S19): 14 documents from 8 suppliers, 13 purchases in the books.</summary>
internal static class Gstr2bSample
{
    public const string Gstin = "27AKXPD4821M1ZM";

    public static readonly (string Name, string Gstin)[] Suppliers =
    [
        ("Gujarat Furniture Works", "24AAGFG1180Q1Z6"),
        ("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT"),
        ("Shree Sai Hardware", "27ACXPS9012D1Z6"),
        ("Ahmedabad Lighting House", "24AAHFA2290R1Z4"),
        ("Solapur Cotton Mills", "27AAFCS4471M1ZV"),
        ("Joshi & Associates", "27AAFFJ6610B1ZS"),
        ("Pune Packaging Co.", "27AAEFP7743N1ZM"),
        ("Deccan Courier Services", "27AAHFD3390K1Z6"),
    ];

    /// <summary>The 11 documents that match the books exactly.</summary>
    public static readonly (int Supplier, string Number, DateTime Date, decimal Taxable, decimal Rate)[] Matched =
    [
        (0, "GFW/1182", new DateTime(2026, 12, 2), 1_40_000m, 18m),
        (1, "MTM/26-27/0611", new DateTime(2026, 12, 4), 98_000m, 18m),
        (2, "SSH/1461", new DateTime(2026, 12, 7), 14_000m, 18m),
        (3, "ALH/26-27/318", new DateTime(2026, 12, 8), 60_000m, 18m),
        (4, "SCM/26-27/0187", new DateTime(2026, 12, 9), 72_000m, 5m),
        (5, "JA/26-27/045", new DateTime(2026, 12, 10), 10_000m, 18m),
        (6, "PPC/26-27/233", new DateTime(2026, 12, 12), 9_500m, 18m),
        (1, "MTM/26-27/0655", new DateTime(2026, 12, 16), 36_000m, 18m),
        (0, "GFW/1219", new DateTime(2026, 12, 19), 30_000m, 18m),
        (4, "SCM/26-27/0203", new DateTime(2026, 12, 22), 50_400m, 5m),
        (7, "DCS/4471", new DateTime(2026, 12, 31), 7_500m, 18m),
    ];

    public static bool InterState(int supplier) => !Suppliers[supplier].Gstin.StartsWith("27", StringComparison.Ordinal);

    public static string Code(int supplier, decimal rate) =>
        InterState(supplier) ? "IN:igst-18" : rate == 5m ? "IN:cgst-sgst-5" : "IN:cgst-sgst-18";

    public static Gstr2bDocument Document(int supplier, string number, DateTime date, decimal taxable, decimal rate)
    {
        var tax = Math.Round(taxable * rate / 100m, 2);
        var inter = InterState(supplier);
        return new Gstr2bDocument
        {
            SupplierGstin = Suppliers[supplier].Gstin, SupplierName = Suppliers[supplier].Name, Number = number, Date = date,
            Value = taxable + tax, PlaceOfSupply = "27", Taxable = taxable,
            Igst = inter ? tax : 0m, Cgst = inter ? 0m : tax / 2, Sgst = inter ? 0m : tax / 2,
        };
    }

    /// <summary>The shop with its 8 suppliers and December's 13 purchases: the 11 that match, MTM/26-27/0702 at ₹51,600 and SSH/1488 that GSTR-2B doesn't have.</summary>
    public static CompanyData Books()
    {
        var data = GstReturnListTests.Shop();
        for (var i = 0; i < Suppliers.Length; i++)
        {
            data.Suppliers.Add(new Supplier
            {
                Id = $"SUP-{i + 1}", Name = Suppliers[i].Name, Email = $"accounts{i + 1}@example.com",
                India = new SupplierIndia { GstStatus = GstStatus.Registered, Gstin = Suppliers[i].Gstin }
            });
        }

        foreach (var (supplier, number, date, taxable, rate) in Matched)
            Purchase(data, supplier, number, date, taxable, rate);
        Purchase(data, 1, "MTM/26-27/0702", new DateTime(2026, 12, 28), 51_600m, 18m);
        Purchase(data, 2, "SSH/1488", new DateTime(2026, 12, 18), 25_000m, 18m);
        return data;
    }

    public static Expense Purchase(CompanyData data, int supplier, string? number, DateTime date, decimal taxable, decimal rate)
    {
        var code = Code(supplier, rate);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, GstReturnListTests.Rules).Resolve(code, date)!, taxable, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var expense = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, SupplierId = $"SUP-{supplier + 1}", Description = "Stock",
            OriginalCurrency = "INR", Quantity = 1, UnitPrice = taxable, Amount = taxable, Total = taxable + tax, TotalUSD = taxable + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = code, TaxParts = parts,
            LineItems = [new() { Description = "Stock", Quantity = 1, UnitPrice = taxable }],
            Gst = number == null ? null : new ExpenseGst { SupplierInvoiceNumber = number }
        };
        data.Expenses.Add(expense);
        return expense;
    }

    /// <summary>December's GSTR-2B as read from the portal's download: the 11 matching documents, MTM/26-27/0702 at ₹52,000, and SSH/1502 and PPC/26-27/251 that the books don't have.</summary>
    public static Gstr2bStatement Statement(string period = "122026")
    {
        var statement = new Gstr2bStatement
        {
            Gstin = Gstin, ReturnPeriod = period, GeneratedOn = new DateTime(2027, 1, 14),
            FileName = $"returns_14012027_R2B_{Gstin}.zip"
        };
        foreach (var (supplier, number, date, taxable, rate) in Matched)
            statement.Documents.Add(Document(supplier, number, date, taxable, rate));
        statement.Documents.Add(Document(1, "MTM/26-27/0702", new DateTime(2026, 12, 28), 52_000m, 18m));
        statement.Documents.Add(Document(2, "SSH/1502", new DateTime(2026, 12, 24), 9_000m, 18m));
        statement.Documents.Add(Document(6, "PPC/26-27/251", new DateTime(2026, 12, 29), 5_000m, 18m));
        return statement;
    }

    /// <summary>The books with December's GSTR-2B imported on 15 January 2027.</summary>
    public static (CompanyData Data, Gstr2bStatement Statement) Imported()
    {
        var data = Books();
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, GstReturnListTests.Reg(data), Statement(), GstReturnListTests.Today);
        return (data, data.Gstr2bStatements.Single());
    }

    public static Gstr2bMatchResult Match(CompanyData data, Gstr2bStatement statement) =>
        Gstr2bMatching.Match(data, GstReturnListTests.Reg(data), statement);

    public static void Choose(Gstr2bStatement statement, Gstr2bItem item, Gstr2bChoiceKind kind, string? expenseId = null) =>
        statement.Choices = Gstr2bMatching.WithChoice(statement, Gstr2bMatching.ChoiceOn(item, kind, GstReturnListTests.Today, expenseId));

    /// <summary>The portal's GSTR-2B JSON for a statement, in the layout since IMS with the amounts on each document.</summary>
    public static string Json(Gstr2bStatement statement)
    {
        static string Doc(Gstr2bDocument d) => string.Create(CultureInfo.InvariantCulture,
            $$"""{"inum":"{{d.Number}}","typ":"R","dt":"{{d.Date:dd-MM-yyyy}}","val":{{d.Value}},"pos":"27","rev":"N","itcavl":"Y","rsn":"","diffprcnt":1,"srctyp":"e-Invoice","irn":"","irngendate":"","txval":{{d.Taxable}},"igst":{{d.Igst}},"cgst":{{d.Cgst}},"sgst":{{d.Sgst}},"cess":0,"imsStatus":"N"}""");

        var suppliers = statement.Documents.GroupBy(d => (d.SupplierGstin, d.SupplierName)).Select(g =>
            $$"""{"ctin":"{{g.Key.SupplierGstin}}","trdnm":"{{g.Key.SupplierName}}","supfildt":"11-01-2027","supprd":"122026","inv":[{{string.Join(",", g.Select(Doc))}}]}""");
        return $$"""{"chksum":"x","data":{"gstin":"{{statement.Gstin}}","rtnprd":"{{statement.ReturnPeriod}}","version":"1.0","gendt":"14-01-2027","itcsumm":{},"docdata":{"b2b":[{{string.Join(",", suppliers)}}]""" + "}}}";
    }
}

/// <summary>Reading the portal's GSTR-2B download (S18), with the field names of a real download in both its layouts.</summary>
public class Gstr2bReaderTests
{
    private static Gstr2bReadResult Read(string json, string name = "returns_R2B.json") => Gstr2bReader.Read(Encoding.UTF8.GetBytes(json), name);

    [Fact(DisplayName = "S18: the December download reads as 14 documents from 8 suppliers with ₹90,900 of GST, made on 14-01-2027")]
    public void TheSampleDownload_ReadsAsTheStatementItWasMadeFrom()
    {
        var result = Read(Gstr2bSample.Json(Gstr2bSample.Statement()), "returns_14012027_R2B_27AKXPD4821M1ZM.json");

        Assert.True(result.IsRead);
        var statement = result.Statement!;
        Assert.Equal("27AKXPD4821M1ZM", statement.Gstin);
        Assert.Equal("122026", statement.ReturnPeriod);
        Assert.Equal(new DateTime(2027, 1, 14), statement.GeneratedOn);
        Assert.Equal(14, statement.Documents.Count);
        Assert.Equal(8, statement.Documents.Select(d => d.SupplierGstin).Distinct().Count());
        Assert.Equal(90_900m, statement.Documents.Sum(d => d.Tax));
        var partly = statement.Documents.Single(d => d.Number == "MTM/26-27/0702");
        Assert.Equal(("27ABMPM5521C1ZT", "Mahalaxmi Timber Mart", new DateTime(2026, 12, 28), 52_000m, 4_680m, 4_680m),
            (partly.SupplierGstin, partly.SupplierName, partly.Date, partly.Taxable, partly.Cgst, partly.Sgst));
        Assert.Equal("122026", partly.SupplierPeriod);
        Assert.Equal(new DateTime(2027, 1, 11), partly.SupplierFiledOn);
        Assert.True(partly.CreditAvailable);
    }

    [Fact]
    public void TheLayoutBeforeIms_AddsUpEachRatesItems_AndReadsNotesIsdAndImports()
    {
        const string json = """
            {"chksum":"x","data":{"gstin":"27AKXPD4821M1ZM","rtnprd":"032020","version":"0.4","gendt":"14-04-2020","docdata":{
              "b2b":[{"ctin":"01AABCE2207R1Z5","trdnm":"Show Room","supfildt":"18-04-2020","supprd":"032020","inv":[
                {"inum":"S008400","dt":"24-11-2016","val":729248.16,"pos":"06","rev":"N","itcavl":"N","rsn":"P","diffprcnt":1,"srctyp":"","irn":"","irngendate":"",
                 "items":[{"num":1,"rt":5,"txval":400,"igst":0,"cgst":200,"sgst":200,"cess":0},{"num":2,"rt":18,"txval":"100.50","igst":0,"cgst":"9.05","sgst":9.05,"cess":1}]}]}],
              "cdnr":[{"ctin":"01AAAAP1208Q1ZS","trdnm":"GSTN","supfildt":"18-04-2020","supprd":"032020","nt":[
                {"ntnum":"533515","typ":"C","suptyp":"R","dt":"23-09-2016","val":729248.16,"pos":"01","rev":"N","itcavl":"Y","rsn":"","diffprcnt":1,"srctyp":"","irn":"","irngendate":"",
                 "items":[{"num":1,"rt":5,"txval":400,"igst":20,"cgst":0,"sgst":0,"cess":0}]}]}],
              "isd":[{"ctin":"16DEFPS8555D1Z7","trdnm":"Good","supfildt":"18-04-2020","supprd":"032020","doclist":[
                {"doctyp":"ISDC","docnum":"1004","oinvnum":"","oinvdt":"","docdt":"05-12-2020","itcelg":"Y","igst":10,"cgst":5,"sgst":5,"cess":0}]}],
              "impg":[{"refdt":"28-11-2019","recdt":"30-11-2019","portcode":"18272A","boenum":"2566282","boedt":"18-11-2019","isamd":"N","txval":123.02,"igst":124.02,"cess":0}],
              "impgsez":[{"ctin":"01AABCE2207R1Z5","trdnm":"GSTN","boe":[{"portcode":"18272A","boenum":"2566282","boedt":"18-11-2019","isamd":"N","txval":123.02,"igst":124.02,"cess":0}]}]
            }}}
            """;

        var statement = Read(json).Statement!;

        var invoice = statement.Documents.Single(d => d.Section == "b2b");
        Assert.Equal((500.50m, 0m, 209.05m, 209.05m, 1m), (invoice.Taxable, invoice.Igst, invoice.Cgst, invoice.Sgst, invoice.Cess));
        Assert.False(invoice.CreditAvailable);
        Assert.Equal("P", invoice.NoCreditReason);
        Assert.Equal("06", invoice.PlaceOfSupply);
        var note = statement.Documents.Single(d => d.Section == "cdnr");
        Assert.Equal((Gstr2bDocumentKind.CreditNote, "533515", -1), (note.Kind, note.Number, note.Sign));
        var isd = statement.Documents.Single(d => d.Section == "isd");
        Assert.Equal((Gstr2bDocumentKind.IsdCreditNote, "1004", new DateTime(2020, 12, 5)), (isd.Kind, isd.Number, isd.Date));
        Assert.Equal(2, statement.Documents.Count(d => d.Kind == Gstr2bDocumentKind.BillOfEntry));
        Assert.Equal("01AABCE2207R1Z5", statement.Documents.Single(d => d.Section == "impgsez").SupplierGstin);
    }

    [Fact]
    public void AZip_IsRead_AndItsFilesAreJoinedIntoOneStatement()
    {
        var all = Gstr2bSample.Statement();
        var first = new Gstr2bStatement { Gstin = all.Gstin, ReturnPeriod = all.ReturnPeriod, Documents = all.Documents.Take(9).ToList() };
        var second = new Gstr2bStatement { Gstin = all.Gstin, ReturnPeriod = all.ReturnPeriod, Documents = all.Documents.Skip(9).ToList() };
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, part) in new[] { ("returns_R2B_1.json", first), ("returns_R2B_2.json", second) })
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(true));
                writer.Write(Gstr2bSample.Json(part));
            }
        }

        var result = Gstr2bReader.Read(bytes.ToArray(), "returns_14012027_R2B_27AKXPD4821M1ZM.zip");

        Assert.Equal(14, result.Statement!.Documents.Count);
        Assert.Equal("returns_14012027_R2B_27AKXPD4821M1ZM.zip", result.Statement.FileName);
    }

    [Fact(DisplayName = "S18: GSTR-2A is told apart from GSTR-2B, and anything else isn't a GSTR-2B download")]
    public void Gstr2a_AndOtherFiles_AreNotRead()
    {
        const string gstr2a = """{"gstin":"27AKXPD4821M1ZM","fp":"122026","b2b":[{"ctin":"27ABMPM5521C1ZT","cfs":"Y","cfs3b":"Y","inv":[]}]}""";
        const string gstr1 = """{"gstin":"27AKXPD4821M1ZM","fp":"122026","b2b":[{"ctin":"27ABMPM5521C1ZT","inv":[]}],"b2cs":[]}""";

        Assert.Equal(Gstr2bReadError.IsGstr2a, Read(gstr2a).Error);
        Assert.Equal(Gstr2bReadError.NotGstr2b, Read(gstr1).Error);
        Assert.Equal(Gstr2bReadError.NotGstr2b, Read("""{"invoices":[]}""").Error);
        Assert.Equal(Gstr2bReadError.NotGstr2b, Read("Date,Amount\n01-12-2026,100").Error);
        Assert.Equal(Gstr2bReadError.NotGstr2b, Read("""{"data":{"gstin":"27AKXPD4821M1ZM","rtnprd":"132026","docdata":{}}}""").Error);
        Assert.Equal(Gstr2bReadError.NotGstr2b, Gstr2bReader.Read([(byte)'P', (byte)'K', 3, 4, 0, 0], "broken.zip").Error);
    }
}

/// <summary>Matching December's GSTR-2B against the books (S19) and the GSTR-2B row it gives the GST Returns page (S14).</summary>
[Collection("ExchangeRateSingleton")]
public class Gstr2bMatchingTests
{
    private static Gstr2bItem Item(Gstr2bMatchResult match, string number) =>
        match.Items.Single(i => (i.Document?.Number ?? i.Purchase!.Number) == number);

    [Theory]
    [InlineData("MTM/26-27/0702", "mtm 26-27 702")]
    [InlineData("GFW/1182", "GFW-001182")]
    [InlineData("SSH/0000", "ssh/0")]
    public void Numbers_MatchIgnoringCaseSpacesLeadingZerosSlashesAndDashes(string number, string written)
    {
        Assert.Equal(Gstr2bMatching.StrictNumber(number), Gstr2bMatching.StrictNumber(written));
    }

    [Fact]
    public void ANumberWithOtherMarks_MatchesOnlyLoosely()
    {
        Assert.NotEqual(Gstr2bMatching.StrictNumber("MTM/26-27/0702"), Gstr2bMatching.StrictNumber("MTM.26.27.0702"));
        Assert.Equal(Gstr2bMatching.LooseNumber("MTM/26-27/0702"), Gstr2bMatching.LooseNumber("MTM.26.27.0702"));
        Assert.NotEqual(Gstr2bMatching.LooseNumber("MTM/26-27/0702"), Gstr2bMatching.LooseNumber("MTM/26-27/0720"));
    }

    [Fact(DisplayName = "S19: 14 in GSTR-2B (₹90,900), 11 matched (₹79,020), 4 to check (3 in GSTR-2B, 1 only in books), ₹88,308 to claim")]
    public void December_MatchesAsSection3Says()
    {
        var (data, statement) = Gstr2bSample.Imported();

        var match = Gstr2bSample.Match(data, statement);

        Assert.Equal((14, 8, 90_900m), (match.DocumentCount, match.SupplierCount, match.Offered));
        Assert.Equal(11, match.Of(Gstr2bMatchKind.Matched).Count);
        Assert.Equal(79_020m, match.MatchedTax);
        Assert.Equal((4, 3, 1), (match.ToCheck, match.ToCheckInGstr2b, match.ToCheckInBooks));
        Assert.Equal(88_308m, match.ClaimTotal);
        Assert.Equal(new GstHeads(25_200m + 10_800m + 5_400m, 23_454m, 23_454m), match.Claim);
        Assert.Empty(match.ToReject);

        var partly = Assert.Single(match.Of(Gstr2bMatchKind.PartlyMatched));
        Assert.Equal(("MTM/26-27/0702", 52_000m, 51_600m, 4_644m), (partly.Document!.Number, partly.Document.Taxable, partly.Purchase!.Taxable, partly.Purchase.Cgst));
        Assert.Equal(9_288m, partly.ClaimTotal);
        Assert.Equal(new[] { "SSH/1502", "PPC/26-27/251" }, match.Of(Gstr2bMatchKind.MissingInBooks).Select(i => i.Document!.Number));
        var missing = Assert.Single(match.Of(Gstr2bMatchKind.MissingInGstr2b));
        Assert.Equal(("SSH/1488", 25_000m, 2_250m, 2_250m), (missing.Purchase!.Number, missing.Purchase.Taxable, missing.Purchase.Cgst, missing.Purchase.Sgst));
        Assert.Equal(0m, missing.ClaimTotal);
    }

    [Fact(DisplayName = "S14: December's GSTR-2B row is Checking with ₹90,900 offered and 4 to check; November's, not imported, is Ready")]
    public void TheGstr2bRow_ShowsTheImportsFigures()
    {
        var (data, _) = Gstr2bSample.Imported();
        GstReturnListTests.Sale(data, new DateTime(2026, 11, 3), 1_00_000m);

        var list = GstReturnList.For(data, GstReturnListTests.Reg(data), new DateTime(2026, 4, 1), GstReturnListTests.Today, GstReturnListTests.Rules, new GstReturnBooks());
        var december = list.Single(e => e.Return.Rule.Id == "gstr-2b" && e.Return.PeriodStart == new DateTime(2026, 12, 1));
        var november = list.Single(e => e.Return.Rule.Id == "gstr-2b" && e.Return.PeriodStart == new DateTime(2026, 11, 1));

        Assert.Equal(GstReturnStatus.Checking, december.Status);
        Assert.Equal((90_900m, GstAmountKind.Offered, 4, 88_308m), (december.Figures.Amount, december.Figures.AmountKind, december.Figures.ToCheck, december.Figures.Credit));
        Assert.Null(november.Figures.Matched);
        Assert.Null(november.Figures.Amount);
    }

    [Fact(DisplayName = "S19: Keep mine, Reject in IMS and Wait settle each document to check, and the row turns Matched")]
    public void Choices_SettleWhatIsToCheck()
    {
        var (data, statement) = Gstr2bSample.Imported();
        var match = Gstr2bSample.Match(data, statement);

        Gstr2bSample.Choose(statement, Item(match, "MTM/26-27/0702"), Gstr2bChoiceKind.KeepMine);
        Gstr2bSample.Choose(statement, Item(match, "SSH/1502"), Gstr2bChoiceKind.RejectInIms);
        Gstr2bSample.Choose(statement, Item(match, "PPC/26-27/251"), Gstr2bChoiceKind.RejectInIms);
        Gstr2bSample.Choose(statement, Item(match, "SSH/1488"), Gstr2bChoiceKind.Wait);
        match = Gstr2bSample.Match(data, statement);

        Assert.Equal(0, match.ToCheck);
        Assert.Equal(2, match.ToReject.Count);
        Assert.Equal(88_308m, match.ClaimTotal);
        var list = GstReturnList.For(data, GstReturnListTests.Reg(data), new DateTime(2026, 4, 1), GstReturnListTests.Today, GstReturnListTests.Rules, new GstReturnBooks());
        Assert.Equal(GstReturnStatus.Matched, list.Single(e => e.Return.Rule.Id == "gstr-2b" && e.Return.PeriodStart == new DateTime(2026, 12, 1)).Status);

        statement.Choices = Gstr2bMatching.WithoutChoice(statement, Item(match, "SSH/1502").Key, Gstr2bChoiceKind.RejectInIms);
        Assert.Equal(1, Gstr2bSample.Match(data, statement).ToCheck);
    }

    [Fact(DisplayName = "S19: a purchase waited for is looked for in January's GSTR-2B, and matches there once the supplier reports it")]
    public void Wait_CarriesThePurchaseToTheNextGstr2b()
    {
        var (data, december) = Gstr2bSample.Imported();
        var reg = GstReturnListTests.Reg(data);
        var waited = Item(Gstr2bSample.Match(data, december), "SSH/1488");
        Gstr2bSample.Choose(december, waited, Gstr2bChoiceKind.Wait);

        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, new Gstr2bStatement { Gstin = Gstr2bSample.Gstin, ReturnPeriod = "012027" }, new DateTime(2027, 2, 14));
        var january = data.Gstr2bStatements.Single(s => s.ReturnPeriod == "012027");
        var waiting = Assert.Single(Gstr2bSample.Match(data, january).Of(Gstr2bMatchKind.MissingInGstr2b));
        Assert.True(waiting.Carried);
        Assert.False(waiting.Settled);

        var reported = Gstr2bSample.Document(2, "SSH/1488", new DateTime(2026, 12, 18), 25_000m, 18m);
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, new Gstr2bStatement { Gstin = Gstr2bSample.Gstin, ReturnPeriod = "012027", Documents = [reported] }, new DateTime(2027, 2, 14));
        january = data.Gstr2bStatements.Single(s => s.ReturnPeriod == "012027");
        Assert.Equal(Gstr2bMatchKind.Matched, Assert.Single(Gstr2bSample.Match(data, january).Items).Kind);
        Assert.Empty(Gstr2bSample.Match(data, december).Of(Gstr2bMatchKind.MissingInGstr2b));
    }

    [Fact(DisplayName = "S19: Link to an expense pairs a document with a purchase, and Unmatch parts them again")]
    public void LinkAndUnmatch_ChangeWhatIsPaired()
    {
        var (data, statement) = Gstr2bSample.Imported();
        var unnumbered = Gstr2bSample.Purchase(data, 2, null, new DateTime(2026, 12, 24), 9_000m, 18m);
        var before = Gstr2bSample.Match(data, statement);
        Assert.Equal(2, before.Of(Gstr2bMatchKind.MissingInGstr2b).Count);

        Gstr2bSample.Choose(statement, Item(before, "SSH/1502"), Gstr2bChoiceKind.Link, unnumbered.Id);
        var linked = Gstr2bSample.Match(data, statement);
        var item = linked.Items.Single(i => i.Document?.Number == "SSH/1502");
        Assert.Equal((Gstr2bMatchKind.Matched, true), (item.Kind, item.Linked));
        Assert.Same(unnumbered, item.Purchase!.Expense);
        Assert.Equal(12, linked.Of(Gstr2bMatchKind.Matched).Count);

        var gfw = Item(linked, "GFW/1182");
        Gstr2bSample.Choose(statement, gfw, Gstr2bChoiceKind.Unmatch, gfw.Purchase!.Expense.Id);
        var unmatched = Gstr2bSample.Match(data, statement);
        Assert.Contains(unmatched.Of(Gstr2bMatchKind.MissingInBooks), i => i.Document!.Number == "GFW/1182");
        Assert.Contains(unmatched.Of(Gstr2bMatchKind.MissingInGstr2b), i => i.Purchase!.Number == "GFW/1182");
    }

    [Fact(DisplayName = "S19: an exact amount and date with a number written differently is Partly matched")]
    public void ANumberWrittenDifferently_IsPartlyMatched()
    {
        var (data, statement) = Gstr2bSample.Imported();
        data.Expenses.Single(e => e.Gst?.SupplierInvoiceNumber == "DCS/4471").Gst = new ExpenseGst { SupplierInvoiceNumber = "DCS.4471" };

        var item = Item(Gstr2bSample.Match(data, statement), "DCS/4471");

        Assert.Equal((Gstr2bMatchKind.PartlyMatched, true), (item.Kind, item.NumberDiffers));
        Assert.Equal(1_350m, item.ClaimTotal);
    }

    [Fact(DisplayName = "S19: a document GSTR-2B gives no credit on sits under Matched and isn't claimed; a credit note takes its credit off")]
    public void NoCreditDocuments_AndCreditNotes()
    {
        var (data, statement) = Gstr2bSample.Imported();
        statement.Documents.Add(Gstr2bSample.Document(3, "ALH/26-27/401", new DateTime(2026, 12, 20), 10_000m, 18m) with { CreditAvailable = false, NoCreditReason = "P" });
        statement.Documents.Add(Gstr2bSample.Document(1, "MTM/CN/12", new DateTime(2026, 12, 30), 1_000m, 18m) with { Kind = Gstr2bDocumentKind.CreditNote, Section = "cdnr" });

        var match = Gstr2bSample.Match(data, statement);

        var blocked = Item(match, "ALH/26-27/401");
        Assert.Equal((Gstr2bMatchKind.Matched, true, 0m), (blocked.Kind, blocked.Settled, blocked.ClaimTotal));
        var note = Item(match, "MTM/CN/12");
        Assert.Equal((Gstr2bMatchKind.MissingInBooks, -180m), (note.Kind, note.ClaimTotal));
        Assert.Equal(90_900m - 180m, match.Offered);
        Assert.Equal(88_308m - 180m, match.ClaimTotal);
    }

    [Fact(DisplayName = "S18: importing December again keeps its id and the choices on documents that haven't changed")]
    public void ImportingAgain_KeepsChoicesOnUnchangedDocuments()
    {
        var (data, statement) = Gstr2bSample.Imported();
        var reg = GstReturnListTests.Reg(data);
        var match = Gstr2bSample.Match(data, statement);
        Gstr2bSample.Choose(statement, Item(match, "MTM/26-27/0702"), Gstr2bChoiceKind.KeepMine);
        Gstr2bSample.Choose(statement, Item(match, "SSH/1502"), Gstr2bChoiceKind.RejectInIms);
        Gstr2bSample.Choose(statement, Item(match, "SSH/1488"), Gstr2bChoiceKind.Wait);

        var recomputed = Gstr2bSample.Statement();
        recomputed.Documents.RemoveAll(d => d.Number == "SSH/1502");
        var corrected = recomputed.Documents.FindIndex(d => d.Number == "MTM/26-27/0702");
        recomputed.Documents[corrected] = recomputed.Documents[corrected] with { Taxable = 51_700m };
        data.Gstr2bStatements = Gstr2bMatching.WithImported(data, reg, recomputed, new DateTime(2027, 1, 16));

        var again = Assert.Single(data.Gstr2bStatements);
        Assert.Equal((statement.Id, new DateTime(2027, 1, 16)), (again.Id, again.ImportedOn));
        Assert.Equal(new[] { Gstr2bChoiceKind.Wait }, again.Choices.Select(c => c.Kind));
        Assert.Equal(13, again.Documents.Count);
    }

    [Fact(DisplayName = "S19: Use GSTR-2B figures changes the ₹51,600 expense to ₹52,000 with ₹4,680 each of CGST and SGST")]
    public void UseFigures_ChangesTheExpenseToGstr2bs()
    {
        var (data, statement) = Gstr2bSample.Imported();
        var reg = GstReturnListTests.Reg(data);
        var partly = Item(Gstr2bSample.Match(data, statement), "MTM/26-27/0702");
        Assert.True(Gstr2bMatching.CanUseFigures(partly.Document!, partly.Purchase!, reg));

        Gstr2bMatching.UseFigures(data, reg, partly.Purchase!, partly.Document!);

        var expense = partly.Purchase!.Expense;
        Assert.Equal((52_000m, 9_360m, 61_360m, 61_360m), (expense.Amount, expense.TaxAmount, expense.Total, expense.TotalUSD));
        Assert.Equal(52_000m, expense.LineItems.Single().Subtotal);
        Assert.All(expense.TaxParts, p => Assert.Equal((52_000m, 4_680m), (p.Taxable, p.Amount)));
        var match = Gstr2bSample.Match(data, statement);
        Assert.Equal((12, 3), (match.Of(Gstr2bMatchKind.Matched).Count, match.ToCheck));
        Assert.Equal(88_380m, match.ClaimTotal);
    }

    [Fact]
    public void AQuarterlyFiler_GetsTheQuarterHoldingTheMonth()
    {
        var data = GstReturnListTests.Shop(SalesTaxFrequency.Quarterly);

        var period = Gstr2bMatching.PeriodFor(GstReturnListTests.Reg(data), new DateTime(2026, 12, 1));

        Assert.Equal((new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)), (period.Start, period.End));
    }

    [Fact]
    public void PurchasesInAnotherCurrencyOrFromUnregisteredSuppliers_AreLeftOut()
    {
        var data = Gstr2bSample.Books();
        data.Expenses[0].OriginalCurrency = "USD";
        data.Suppliers[5].India = new SupplierIndia { GstStatus = GstStatus.Unregistered, Gstin = data.Suppliers[5].India!.Gstin };

        var purchases = Gstr2bMatching.Purchases(data, GstReturnListTests.Reg(data));

        Assert.Equal(11, purchases.Count);
    }
}

/// <summary>Imported GSTR-2B statements and their choices survive a save and a reopen, and a company that never imported one writes no file for them.</summary>
public class Gstr2bPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-g2b-{Guid.NewGuid():N}.argo");
    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    [Fact]
    public async Task Statements_SurviveASaveAndReopen_AndNoneWritesNoFile()
    {
        var service = Service();
        await service.CreateCompanyAsync(_file, "GST Co");
        var temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        var path = Path.Combine(temp, "gstr2bStatements.json");
        var data = await service.LoadCompanyDataAsync(temp);
        Assert.Null(data.Gstr2bStatements);

        var statement = Gstr2bSample.Statement();
        statement.Id = "G2B-001";
        statement.RegistrationId = "in";
        statement.PeriodStart = new DateTime(2026, 12, 1);
        statement.PeriodEnd = new DateTime(2026, 12, 31);
        statement.Documents[0] = statement.Documents[0] with { CreditAvailable = false, NoCreditReason = "C" };
        statement.Choices.Add(new Gstr2bChoice { Key = "exp:EXP-13", Kind = Gstr2bChoiceKind.Wait, MadeOn = new DateTime(2027, 1, 15) });
        data.Gstr2bStatements = [statement];
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);
        Assert.True(File.Exists(path));

        var reopened = Service();
        var temp2 = await reopened.OpenCompanyAsync(_file);
        _temps.Add(temp2);
        var loaded = Assert.Single((await reopened.LoadCompanyDataAsync(temp2)).Gstr2bStatements!);
        Assert.Equal(14, loaded.Documents.Count);
        Assert.Equal(statement.Documents[0], loaded.Documents[0]);
        Assert.Equal(statement.Choices, loaded.Choices);
        Assert.Equal((new DateTime(2027, 1, 14), "122026"), (loaded.GeneratedOn, loaded.ReturnPeriod));

        data.Gstr2bStatements = null;
        await service.SaveCompanyDataAsync(temp, data);
        Assert.False(File.Exists(path));
    }

    public void Dispose()
    {
        foreach (var temp in _temps)
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }

        try { File.Delete(_file); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }
}

using System.IO.Compression;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.AccountantExports;
using Xunit;

namespace ArgoBooks.Tests.Services.AccountantExports;

/// <summary>The DATEV-Format files a German tax adviser imports, checked against the format description on developer.datev.de.</summary>
[Collection("ExchangeRateSingleton")]
public class DatevExportTests
{
    private static readonly DateTime YearStart = new(2025, 1, 1);
    private static readonly DateTime YearEnd = new(2025, 12, 31);
    private static readonly DateTime CreatedAt = new(2026, 1, 15, 10, 30, 0);

    private const string BookingHeadings =
        "Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;WKZ Umsatz;Kurs;Basis-Umsatz;WKZ Basis-Umsatz;Konto;" +
        "Gegenkonto (ohne BU-Schlüssel);BU-Schlüssel;Belegdatum;Belegfeld 1;Belegfeld 2;Skonto;Buchungstext";

    private static CompanyData Bakery()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Germany";
        data.Settings.Company.Name = "Bäckerei Müller GmbH";
        data.Settings.Localization.Currency = "EUR";

        data.Categories.Add(new Category { Id = "CAT-REV-001", Type = CategoryType.Revenue, Name = "Brot" });
        data.Categories.Add(new Category { Id = "CAT-EXP-001", Type = CategoryType.Expense, Name = "Miete" });
        data.Categories.Add(new Category { Id = "CAT-EXP-002", Type = CategoryType.Expense, Name = "Zutaten" });
        data.Products.Add(new Product { Id = "PRD-001", Name = "Brot", CategoryId = "CAT-REV-001" });
        data.Products.Add(new Product { Id = "PRD-002", Name = "Ladenmiete", CategoryId = "CAT-EXP-001", Type = CategoryType.Expense });
        data.Products.Add(new Product { Id = "PRD-003", Name = "Mehl", CategoryId = "CAT-EXP-002", Type = CategoryType.Expense });

        data.Customers.Add(new Customer { Id = "CUS-001", Name = "Anna Schmidt" });
        data.Customers.Add(new Customer
        {
            Id = "CUS-002", Name = "Jonas Weber", CompanyName = "Café Sonne GmbH", Email = "info@cafe-sonne.de", Phone = "030 1234567",
            Address = new Address { Street = "Hauptstraße 5", ZipCode = "10115", City = "Berlin", Country = "Germany" }
        });
        data.Suppliers.Add(new Supplier { Id = "SUP-001", Name = "Hausverwaltung Schulz" });
        data.Suppliers.Add(new Supplier
        {
            Id = "SUP-002", Name = "Mehl AG", Email = "rechnung@mehl.de", Website = "mehl.de", TaxNumber = "DE123456789",
            Notes = "Lieferung dienstags",
            Address = new Address { Street = "Mühlenweg 1", ZipCode = "20095", City = "Hamburg", Country = "Germany" }
        });

        data.OwnerMoney.Add(new OwnerMoneyEntry
        {
            Id = "OWN-00001", Direction = OwnerMoneyDirection.In, Amount = 5000m, Date = new DateTime(2025, 1, 2), Currency = "EUR",
            Description = "Einlage"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-00001", Date = new DateTime(2025, 1, 15), OriginalCurrency = "EUR", ReferenceNumber = "BON-0001",
            Description = "Brotverkauf",
            LineItems = [new LineItem { ProductId = "PRD-001", Description = "Brot", Quantity = 50, UnitPrice = 2m, TaxRate = 0.19m }],
            Subtotal = 100m, TaxAmount = 19m, Total = 119m
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-00001", Date = new DateTime(2025, 1, 31), SupplierId = "SUP-001", OriginalCurrency = "EUR",
            ReferenceNumber = "MIETE-01", Description = "Miete Januar",
            LineItems = [new LineItem { ProductId = "PRD-002", Description = "Ladenmiete", Quantity = 1, UnitPrice = 1000m }],
            Amount = 1000m, Total = 1000m
        });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-00001", InvoiceNumber = "RE-2025-001", CustomerId = "CUS-002", IssueDate = new DateTime(2025, 2, 3),
            DueDate = new DateTime(2025, 3, 5), OriginalCurrency = "EUR", Total = 214m, TaxAmount = 14m
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-00002", Date = new DateTime(2025, 2, 3), CustomerId = "CUS-002", InvoiceId = "INV-00001", OriginalCurrency = "EUR",
            LineItems = [new LineItem { ProductId = "PRD-001", Description = "Brot", Quantity = 100, UnitPrice = 2m, TaxRate = 0.07m }],
            Subtotal = 200m, TaxAmount = 14m, Total = 214m
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-00001", Date = new DateTime(2025, 2, 20), Amount = 214m, InvoiceId = "INV-00001", RevenueId = "REV-00002",
            CustomerId = "CUS-002", OriginalCurrency = "EUR"
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-00002", Date = new DateTime(2025, 3, 10), SupplierId = "SUP-002", OriginalCurrency = "EUR",
            ReferenceNumber = "R 4711/25", Description = "Mehl", DueDate = new DateTime(2025, 4, 9), PaidDate = new DateTime(2025, 4, 1),
            LineItems = [new LineItem { ProductId = "PRD-003", Description = "Mehl", Quantity = 1, UnitPrice = 500m, TaxRate = 0.07m }],
            Amount = 500m, TaxAmount = 35m, Total = 535m
        });
        return data;
    }

    private static AccountantExportSettings Settings(DatevChart chart = DatevChart.Skr03) => new()
    {
        DatevChart = chart, DatevAdviserNumber = "4711", DatevClientNumber = "12345"
    };

    private static Dictionary<string, string> Files(CompanyData data, AccountantExportSettings settings) =>
        DatevPackage.Build(data, YearStart, YearEnd, settings, CreatedAt).Files
            .ToDictionary(f => f.Name, f => DatevFiles.Windows1252.GetString(f.Content));

    private static string[] Lines(string text)
    {
        Assert.EndsWith("\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        return text[..^2].Split("\r\n");
    }

    /// <summary>Checks a record line has every column of its format, and that the columns after the ones the export fills are left empty.</summary>
    private static void AssertRecord(string line, int columns, string filled)
    {
        var fields = line.Split(';');
        Assert.Equal(columns, fields.Length);
        var filledCount = filled.Split(';').Length;
        Assert.Equal(filled, string.Join(";", fields.Take(filledCount)));
        Assert.All(fields.Skip(filledCount), f => Assert.True(f is "" or "\"\"", $"Unexpected field {f}"));
    }

    [Fact]
    public void SampleBooks_GiveOneBatchForEachMonthAndTheCustomersAndSuppliers()
    {
        var files = Files(Bakery(), Settings());

        Assert.Equal(
        [
            "EXTF_Buchungsstapel_2025-01.csv", "EXTF_Buchungsstapel_2025-02.csv", "EXTF_Buchungsstapel_2025-03.csv",
            "EXTF_Buchungsstapel_2025-04.csv", "EXTF_Debitoren_Kreditoren.csv"
        ], files.Keys);
    }

    [Fact]
    public void BookingBatch_HeaderFollowsTheDatevFormat()
    {
        var lines = Lines(Files(Bakery(), Settings())["EXTF_Buchungsstapel_2025-01.csv"]);

        Assert.Equal(
            "\"EXTF\";700;21;\"Buchungsstapel\";13;20260115103000000;;\"RE\";\"\";\"\";4711;12345;20250101;4;20250101;20250131;" +
            "\"Argo Books 01/2025\";\"\";1;0;0;\"EUR\";;\"\";;;\"03\";;;\"\";\"\"",
            lines[0]);

        var header = lines[0].Split(';');
        Assert.Equal(31, header.Length);
        Assert.Matches(@"^\d{17}$", header[5]);
        Assert.Matches(@"^\d{4,7}$", header[10]);
        Assert.Matches(@"^\d{1,5}$", header[11]);
        Assert.Matches(@"^\d{8}$", header[12]);
    }

    [Fact]
    public void BookingBatch_HasDatevsColumnHeadings()
    {
        var headings = Lines(Files(Bakery(), Settings())["EXTF_Buchungsstapel_2025-01.csv"])[1].Split(';');

        Assert.Equal(125, headings.Length);
        Assert.Equal(BookingHeadings, string.Join(";", headings.Take(14)));
        Assert.Equal("Festschreibung", headings[113]);
        Assert.Equal("Generalumkehr (GU)", headings[117]);
        Assert.Equal(headings.Length, headings.Distinct().Count());
    }

    [Fact]
    public void January_BooksOwnerMoneyACashSaleAndRent()
    {
        var lines = Lines(Files(Bakery(), Settings())["EXTF_Buchungsstapel_2025-01.csv"]);

        Assert.Equal(5, lines.Length);
        AssertRecord(lines[2], 125, "5000,00;\"S\";\"\";;;\"\";1200;1890;\"\";0201;\"OWN-00001\";\"\";;\"Einlage\"");
        AssertRecord(lines[3], 125, "119,00;\"S\";\"\";;;\"\";1200;8200;\"3\";1501;\"BON-0001\";\"\";;\"Brotverkauf\"");
        AssertRecord(lines[4], 125, "1000,00;\"H\";\"\";;;\"\";1200;4210;\"\";3101;\"MIETE-01\";\"\";;\"Miete Januar\"");
    }

    [Fact]
    public void February_BooksTheInvoiceAgainstTheCustomer_AndItsPayment()
    {
        var lines = Lines(Files(Bakery(), Settings())["EXTF_Buchungsstapel_2025-02.csv"]);

        Assert.Equal(4, lines.Length);
        Assert.Contains(";20250201;20250228;\"Argo Books 02/2025\";", lines[0]);
        AssertRecord(lines[2], 125, "214,00;\"S\";\"\";;;\"\";10002;8200;\"2\";0302;\"RE-2025-001\";\"\";;\"Café Sonne GmbH\"");
        AssertRecord(lines[3], 125, "214,00;\"S\";\"\";;;\"\";1200;10002;\"\";2002;\"RE-2025-001\";\"\";;\"Café Sonne GmbH\"");
    }

    [Fact]
    public void Bill_IsBookedToTheSupplierWhenReceived_AndFromTheBankWhenPaid()
    {
        var files = Files(Bakery(), Settings());

        var march = Lines(files["EXTF_Buchungsstapel_2025-03.csv"]);
        Assert.Equal(3, march.Length);
        AssertRecord(march[2], 125, "535,00;\"H\";\"\";;;\"\";70002;4900;\"8\";1003;\"R4711/25\";\"\";;\"Mehl\"");

        var april = Lines(files["EXTF_Buchungsstapel_2025-04.csv"]);
        Assert.Equal(3, april.Length);
        AssertRecord(april[2], 125, "535,00;\"H\";\"\";;;\"\";1200;70002;\"\";0104;\"R4711/25\";\"\";;\"Mehl\"");
    }

    [Fact]
    public void EveryBookingLine_MatchesTheFieldFormats()
    {
        var amount = new Regex(@"^\d{1,10},\d{2}$");
        var side = new Regex(@"^""[SH]""$");
        var account = new Regex(@"^[1-9]\d{0,8}$");
        var taxKey = new Regex(@"^""\d{0,4}""$");
        var day = new Regex(@"^(0[1-9]|[12]\d|3[01])(0[1-9]|1[0-2])$");
        var document = new Regex(@"^""[A-Za-z0-9_$&%*+\-/]{0,36}""$");

        var files = Files(Bakery(), Settings());
        foreach (var (name, text) in files.Where(f => f.Key.StartsWith("EXTF_Buchungsstapel", StringComparison.Ordinal)))
        {
            foreach (var line in Lines(text).Skip(2))
            {
                var fields = line.Split(';');
                Assert.Equal(125, fields.Length);
                Assert.Matches(amount, fields[0]);
                Assert.Matches(side, fields[1]);
                Assert.Matches(account, fields[6]);
                Assert.Matches(account, fields[7]);
                Assert.Matches(taxKey, fields[8]);
                Assert.Matches(day, fields[9]);
                Assert.Matches(document, fields[10]);
                Assert.True(fields[13].Length <= 62, name);
            }
        }
    }

    [Fact]
    public void Contacts_CarryTheCustomersAndSuppliersBooked_WithoutTaxOrBankDetails()
    {
        var text = Files(Bakery(), Settings())["EXTF_Debitoren_Kreditoren.csv"];
        var lines = Lines(text);

        Assert.Equal(
            "\"EXTF\";700;16;\"Debitoren/Kreditoren\";5;20260115103000000;;\"RE\";\"\";\"\";4711;12345;20250101;4;;;\"\";\"\";;;;\"\";;\"\";;;\"03\";;;\"\";\"\"",
            lines[0]);
        Assert.Equal(31, lines[0].Split(';').Length);

        var headings = lines[1].Split(';');
        Assert.Equal(254, headings.Length);
        Assert.Equal(["Konto", "Name (Adressattyp Unternehmen)"], headings.Take(2));
        Assert.Equal("Adressattyp", headings[6]);
        Assert.Equal("Straße", headings[15]);
        Assert.Equal("Postleitzahl", headings[17]);
        Assert.Equal("E-Mail", headings[32]);
        Assert.Equal("Internet", headings[34]);

        Assert.Equal(4, lines.Length);
        AssertRecord(lines[2], 254,
            "10002;\"Café Sonne GmbH\";\"\";\"\";\"\";\"\";\"2\";\"Café Sonne GmbH\";\"\";\"\";\"\";\"\";\"\";\"\";\"STR\";\"Hauptstraße 5\";\"\";" +
            "\"10115\";\"Berlin\";\"DE\";\"\";\"\";\"\";\"\";\"\";;;;\"030 1234567\";\"\";\"\";\"\";\"info@cafe-sonne.de\";\"\";\"\"");
        AssertRecord(lines[3], 254,
            "70002;\"Mehl AG\";\"\";\"\";\"\";\"\";\"2\";\"Mehl AG\";\"\";\"\";\"\";\"\";\"\";\"\";\"STR\";\"Mühlenweg 1\";\"\";" +
            "\"20095\";\"Hamburg\";\"DE\";\"\";\"\";\"\";\"\";\"\";;;;\"\";\"\";\"\";\"\";\"rechnung@mehl.de\";\"\";\"mehl.de\"");

        Assert.DoesNotContain("DE123456789", text);
        Assert.DoesNotContain("Lieferung", text);
        Assert.DoesNotContain("Anna Schmidt", text);
        Assert.DoesNotContain("Hausverwaltung", text);
    }

    [Fact]
    public void Files_AreWindows1252WithoutAByteOrderMark()
    {
        var file = DatevPackage.Build(Bakery(), YearStart, YearEnd, Settings(), CreatedAt).Files
            .Single(f => f.Name == "EXTF_Debitoren_Kreditoren.csv");

        Assert.NotEqual(0xEF, file.Content[0]);
        Assert.Equal((byte)'"', file.Content[0]);
        Assert.Contains((byte)0xE9, file.Content);
        Assert.Contains((byte)0xDF, file.Content);
        Assert.Contains((byte)0xFC, file.Content);
        Assert.DoesNotContain((byte)0xC3, file.Content);
    }

    [Fact]
    public void Skr04_UsesItsOwnAccountsAndSaysSoInTheHeader()
    {
        var lines = Lines(Files(Bakery(), Settings(DatevChart.Skr04))["EXTF_Buchungsstapel_2025-01.csv"]);

        Assert.EndsWith(";\"EUR\";;\"\";;;\"04\";;;\"\";\"\"", lines[0]);
        AssertRecord(lines[2], 125, "5000,00;\"S\";\"\";;;\"\";1800;2180;\"\";0201;\"OWN-00001\";\"\";;\"Einlage\"");
        AssertRecord(lines[3], 125, "119,00;\"S\";\"\";;;\"\";1800;4200;\"3\";1501;\"BON-0001\";\"\";;\"Brotverkauf\"");
        AssertRecord(lines[4], 125, "1000,00;\"H\";\"\";;;\"\";1800;6310;\"\";3101;\"MIETE-01\";\"\";;\"Miete Januar\"");
    }

    [Fact]
    public void OwnersAccountNumber_IsUsed_AndLabelledInTheAccountLabelsFile()
    {
        var settings = Settings();
        settings.Skr03Accounts[BookAccountKeys.Expense("CAT-EXP-002")] = "4901";
        var files = Files(Bakery(), settings);

        AssertRecord(Lines(files["EXTF_Buchungsstapel_2025-03.csv"])[2], 125,
            "535,00;\"H\";\"\";;;\"\";70002;4901;\"8\";1003;\"R4711/25\";\"\";;\"Mehl\"");

        var labels = Lines(files["EXTF_Kontenbeschriftungen.csv"]);
        Assert.Equal(
            "\"EXTF\";700;20;\"Kontenbeschriftungen\";3;20260115103000000;;\"RE\";\"\";\"\";4711;12345;20250101;4;;;\"\";\"\";;;;\"\";;\"\";;;\"03\";;;\"\";\"\"",
            labels[0]);
        Assert.Equal("Konto;Kontobeschriftung;SprachId;Kontenbeschriftung lang", labels[1]);
        Assert.Equal(["4901;\"Zutaten\";\"de-DE\";\"Zutaten\""], labels[2..]);
    }

    [Fact]
    public void Builder_ListsTheAccountsUsed_WithTheirDefaults()
    {
        var export = new DatevBookingBuilder(Bakery(), YearStart, YearEnd, DatevChart.Skr03).Build();

        Assert.Equal(7, export.Bookings.Count);
        Assert.Equal(0, export.WaitingForRates);
        var numbers = export.Accounts.ToDictionary(a => a.Key, a => a.Number);
        Assert.Equal("1200", numbers[DatevAccountKeys.Bank]);
        Assert.Equal("1890", numbers[DatevAccountKeys.OwnerContributions]);
        Assert.Equal("8200", numbers[BookAccountKeys.Revenue("CAT-REV-001")]);
        Assert.Equal("4210", numbers[BookAccountKeys.Expense("CAT-EXP-001")]);
        Assert.Equal("4900", numbers[BookAccountKeys.Expense("CAT-EXP-002")]);
        Assert.Equal(["10002", "70002"], export.Contacts.Select(c => c.Account));
    }

    [Fact]
    public void PersonalAccounts_ComeFromTheIdsNumber_AndAnIdWithoutOneTakesTheNextFree()
    {
        var data = Bakery();
        data.Customers.Add(new Customer { Id = "CUS-005", Name = "Lena Fischer" });
        data.Customers.Add(new Customer { Id = "ACME", Name = "Acme" });
        foreach (var (id, customer) in new[] { ("REV-00003", "CUS-005"), ("REV-00004", "ACME"), ("REV-00005", "") })
        {
            data.Revenues.Add(new Revenue
            {
                Id = id, Date = new DateTime(2025, 6, 1), CustomerId = customer, OriginalCurrency = "EUR",
                PaymentStatus = RevenuePaymentStatus.Unpaid, Subtotal = 10m, Total = 10m
            });
        }

        var export = new DatevBookingBuilder(data, YearStart, YearEnd, DatevChart.Skr03).Build();
        var june = export.Bookings.Where(b => b.Date.Month == 6).ToDictionary(b => b.Document, b => b.Account);

        Assert.Equal("10005", june["REV-00003"]);
        Assert.Equal("10006", june["REV-00004"]);
        Assert.Equal("10000", june["REV-00005"]);
        var walkIn = export.Contacts.Single(c => c.Account == "10000");
        Assert.Equal("Diverse Debitoren", walkIn.Name);
        Assert.DoesNotContain(export.Contacts, c => c.Account == "10001");
    }

    [Fact]
    public void Zip_HoldsEveryFile()
    {
        var (files, _) = DatevPackage.Build(Bakery(), YearStart, YearEnd, Settings(), CreatedAt);
        using var stream = new MemoryStream();
        DatevPackage.WriteZip(stream, files);

        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(files.Select(f => f.Name), zip.Entries.Select(e => e.FullName));
        using var reader = new MemoryStream();
        zip.Entries[0].Open().CopyTo(reader);
        Assert.Equal(files[0].Content, reader.ToArray());
    }

    [Theory]
    [InlineData(19, true, "3")]
    [InlineData(7, true, "2")]
    [InlineData(19, false, "9")]
    [InlineData(7, false, "8")]
    [InlineData(0, true, "")]
    [InlineData(13, false, "")]
    public void TaxKey_IsDatevsKeyForGermanVat(int rate, bool onSales, string key) =>
        Assert.Equal(key, DatevBookingBuilder.TaxKey(rate, onSales));

    [Theory]
    [InlineData("1001", "1", true)]
    [InlineData("9999999", "99999", true)]
    [InlineData("1000", "1", false)]
    [InlineData("10000000", "1", false)]
    [InlineData("4711", "0", false)]
    [InlineData("4711", "100000", false)]
    [InlineData("47a1", "12", false)]
    [InlineData("", "12", false)]
    public void Client_NumbersMustBeInDatevsRanges(string adviser, string client, bool valid) =>
        Assert.Equal(valid, new DatevClient(adviser, client).IsValid);

    [Theory]
    [InlineData("RE 2025/001", "RE2025/001")]
    [InlineData("Rechnung #12 (ä)", "Rechnung12")]
    [InlineData("A-1_2$3&4%5*6+7", "A-1_2$3&4%5*6+7")]
    [InlineData("1234567890123456789012345678901234567890", "123456789012345678901234567890123456")]
    public void DocumentField_KeepsOnlyWhatDatevAllows(string value, string expected) =>
        Assert.Equal(expected, DatevFiles.DocumentField(value));

    [Theory]
    [InlineData("0420", "420")]
    [InlineData("1200", "1200")]
    [InlineData("0000", "0")]
    public void AccountNumber_DropsLeadingZerosLikeDatevsSample(string number, string expected) =>
        Assert.Equal(expected, DatevFiles.AccountNumber(number));

    [Theory]
    [InlineData("4901", true)]
    [InlineData("85", true)]
    [InlineData("0", false)]
    [InlineData("12345", false)]
    [InlineData("12a4", false)]
    [InlineData("", false)]
    public void OwnersAccountNumber_MustFitTheFourDigitAccounts(string number, bool valid) =>
        Assert.Equal(valid, DatevCharts.IsValidNumber(number));

    [Fact]
    public void Charts_OfferBothNumbersForEveryAccount_AndEveryDefaultIsOffered()
    {
        var skr03 = DatevCharts.AccountsOf(DatevChart.Skr03);
        var skr04 = DatevCharts.AccountsOf(DatevChart.Skr04);

        Assert.Equal(skr03.Count, skr04.Count);
        Assert.Equal(skr03.Count, skr03.Select(a => a.Number).Distinct().Count());
        Assert.Equal(skr04.Count, skr04.Select(a => a.Number).Distinct().Count());
        Assert.All(skr03.Concat(skr04), a => Assert.Matches(@"^\d{4}$", a.Number));

        foreach (var chart in new[] { DatevChart.Skr03, DatevChart.Skr04 })
        {
            foreach (var key in new[]
                     {
                         DatevAccountKeys.Bank, DatevAccountKeys.StockPurchases, DatevAccountKeys.AssetPurchases, DatevAccountKeys.AssetSales,
                         DatevAccountKeys.SalesTaxPayments, DatevAccountKeys.Refunds, DatevAccountKeys.BadDebts,
                         DatevAccountKeys.OwnerContributions, DatevAccountKeys.OwnerDraws, DatevAccountKeys.Loans
                     })
                Assert.NotNull(DatevCharts.NameOf(chart, DatevCharts.DefaultFor(chart, key, key)));
        }
    }

    [Theory]
    [InlineData("Miete", "4210", "6310")]
    [InlineData("Office rent", "4210", "6310")]
    [InlineData("Strom", "4240", "6325")]
    [InlineData("Werbung", "4600", "6600")]
    [InlineData("Telefon", "4920", "6805")]
    [InlineData("Software", "4806", "6495")]
    [InlineData("Bank fees", "4970", "6855")]
    [InlineData("Allerlei", "4900", "6300")]
    public void ExpenseCategories_StartOnTheAccountTheirNameSuggests(string name, string skr03, string skr04)
    {
        var key = BookAccountKeys.Expense("CAT-1");

        Assert.Equal(skr03, DatevCharts.DefaultFor(DatevChart.Skr03, key, name));
        Assert.Equal(skr04, DatevCharts.DefaultFor(DatevChart.Skr04, key, name));
    }

    [Theory]
    [InlineData("Germany", true)]
    [InlineData("DE", true)]
    [InlineData("Austria", false)]
    [InlineData("Canada", false)]
    [InlineData(null, false)]
    public void Datev_IsOfferedOnlyToGermanCompanies(string? country, bool offered) =>
        Assert.Equal(offered, AccountantExportAvailability.OffersDatev(country));

    [Fact]
    public void FinancialYears_RunFromTheFirstRecordToToday_AndStartOnTheLastYearEnded()
    {
        var data = Bakery();
        var today = new DateTime(2026, 6, 30);

        var years = AccountantExportAvailability.FinancialYears(data, today);

        Assert.Equal([2026, 2025], years);
        Assert.Equal(2025, AccountantExportAvailability.DefaultYear(years, data, today));
        Assert.Equal([2026], AccountantExportAvailability.FinancialYears(new CompanyData(), today));
        Assert.Equal(2026, AccountantExportAvailability.DefaultYear([2026], new CompanyData(), today));
    }
}

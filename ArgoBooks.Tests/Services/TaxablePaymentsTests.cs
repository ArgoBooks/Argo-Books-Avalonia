using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Contractors;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Contractors;
using ArgoBooks.Core.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

[Collection("ExchangeRateSingleton")]
public class TaxablePaymentsTests
{
    // 51 824 753 556 and 53 004 085 616 pass the ATO's check; the second has its last digit changed so it fails.
    private const string GoodAbn = "51824753556";
    private const string OtherGoodAbn = "53004085616";
    private const string BadAbn = "53004085617";

    private static Supplier Tradie(string id = "P1") => new()
    {
        Id = id, Name = "Sam's Plumbing", IsContractor = true, ContractorKind = ContractorKind.Person,
        TaxGivenName = "Sam Alex", TaxSurname = "Nguyen", TaxNumber = GoodAbn, Phone = "+61 412 345 678",
        Address = new() { Street = "1 George St", City = "Parramatta", State = "NSW", ZipCode = "2150", Country = "Australia" }
    };

    private static Supplier Cleaners(string id = "B1") => new()
    {
        Id = id, Name = "Sparkle Clean", IsContractor = true, ContractorKind = ContractorKind.Business,
        TaxLegalName = "Sparkle Clean Pty Ltd", TaxNumber = OtherGoodAbn,
        Address = new() { Street = "9 Queen St", City = "Brisbane", State = "QLD", ZipCode = "4000", Country = "Australia" }
    };

    private static CompanyData Company(string country = "Australia")
    {
        var data = new CompanyData();
        var c = data.Settings.Company;
        c.Country = country;
        c.Name = "Harbour Builds";
        c.Address = "5 Pitt St";
        c.City = "Sydney";
        c.ProvinceState = "NSW";
        c.PostalCode = "2000";
        c.Abn = GoodAbn;
        c.PayrollContactName = "Alex Harbour";
        c.PayrollContactPhone = "02 5550 1234";
        return data;
    }

    private static Expense Paid(string id, string supplier, DateTime date, decimal total, decimal gst = 0m, string currency = "AUD") => new()
    {
        Id = id, Date = date, SupplierId = supplier, Total = total, TaxAmount = gst,
        OriginalCurrency = currency, PaymentMethod = PaymentMethod.BankTransfer
    };

    private static CompanyData Paying(Supplier contractor)
    {
        var data = Company();
        data.Suppliers.Add(contractor);
        data.Expenses.Add(Paid("E1", contractor.Id, new DateTime(2025, 8, 1), 1100m, 100m));
        return data;
    }

    [Fact]
    public void YearLabelAndPeriod_RunFromJulyToJune()
    {
        Assert.Equal("2025-26", TaxablePaymentsService.YearLabel(2026));
        Assert.Equal("1999-00", TaxablePaymentsService.YearLabel(2000));
        Assert.Equal((new DateTime(2025, 7, 1), new DateTime(2026, 6, 30)), TaxablePaymentsService.Period(2026));
        Assert.Equal(2026, TaxablePaymentsService.YearEndingOf(new DateTime(2026, 6, 30)));
        Assert.Equal(2027, TaxablePaymentsService.YearEndingOf(new DateTime(2026, 7, 1)));
    }

    [Fact]
    public void Build_ThirtiethOfJuneIsTheOldYearAndFirstOfJulyTheNew()
    {
        var data = Company();
        data.Suppliers.Add(Tradie());
        data.Expenses.AddRange([
            Paid("E0", "P1", new DateTime(2025, 6, 30), 50m),
            Paid("E1", "P1", new DateTime(2025, 7, 1), 100m),
            Paid("E2", "P1", new DateTime(2026, 6, 30), 200m),
            Paid("E3", "P1", new DateTime(2026, 7, 1), 400m),
        ]);

        Assert.Equal(300m, TaxablePaymentsService.Build(data, 2026).Payees.Single().GrossPaid);
        Assert.Equal(400m, TaxablePaymentsService.Build(data, 2027).Payees.Single().GrossPaid);
        Assert.Equal(50m, TaxablePaymentsService.Build(data, 2025).Payees.Single().GrossPaid);
        Assert.Equal([2027, 2026, 2025], TaxablePaymentsService.Years(data));
    }

    [Fact]
    public void Build_CountsABillOnTheDayItWasPaid()
    {
        var data = Company();
        data.Suppliers.Add(Tradie());
        var paidAfterJune = Paid("B1", "P1", new DateTime(2026, 6, 10), 1000m);
        paidAfterJune.DueDate = new DateTime(2026, 7, 10);
        paidAfterJune.PaidDate = new DateTime(2026, 7, 2);
        var unpaid = Paid("B2", "P1", new DateTime(2026, 5, 1), 700m);
        unpaid.DueDate = new DateTime(2026, 6, 1);
        var paidBeforeJune = Paid("B3", "P1", new DateTime(2025, 6, 20), 300m);
        paidBeforeJune.DueDate = new DateTime(2025, 7, 20);
        paidBeforeJune.PaidDate = new DateTime(2025, 7, 15);
        data.Expenses.AddRange([paidAfterJune, unpaid, paidBeforeJune]);

        Assert.Equal(300m, TaxablePaymentsService.Build(data, 2026).Payees.Single().GrossPaid);
        Assert.Equal(1000m, TaxablePaymentsService.Build(data, 2027).Payees.Single().GrossPaid);
    }

    [Fact]
    public void Build_GrossIncludesTheGstAndTheGstIsShownOnItsOwn()
    {
        var data = Company();
        data.Suppliers.Add(Cleaners());
        data.Expenses.AddRange([
            Paid("E1", "B1", new DateTime(2025, 9, 1), 1100m, 100m),
            Paid("E2", "B1", new DateTime(2026, 2, 1), 550m, 50m),
        ]);

        var payee = TaxablePaymentsService.Build(data, 2026).Payees.Single();

        Assert.Equal(1650m, payee.GrossPaid);
        Assert.Equal(150m, payee.Gst);
        Assert.Equal(0m, payee.TaxWithheld);
    }

    [Fact]
    public void Build_DropsTheCentsFromEachContractorsTotals()
    {
        var data = Company();
        data.Suppliers.AddRange([Tradie(), Cleaners()]);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 8, 1), 100.99m, 9.18m),
            Paid("E2", "P1", new DateTime(2025, 9, 1), 200.50m, 18.23m),
            Paid("E3", "B1", new DateTime(2025, 10, 1), 1234.99m, 112.27m),
        ]);

        var report = TaxablePaymentsService.Build(data, 2026);
        var tradie = report.Payees.Single(p => p.SupplierId == "P1");
        var cleaners = report.Payees.Single(p => p.SupplierId == "B1");

        Assert.Equal(301m, tradie.GrossPaid);
        Assert.Equal(27m, tradie.Gst);
        Assert.Equal(1234m, cleaners.GrossPaid);
        Assert.Equal(112m, cleaners.Gst);
        Assert.Equal(1535m, report.TotalGrossPaid);
        Assert.Equal(139m, report.TotalGst);
    }

    [Fact]
    public void Build_ListsOnlySuppliersMarkedAsContractorsThatWerePaidInTheYear()
    {
        var data = Company();
        var supplier = Cleaners("S1");
        supplier.IsContractor = false;
        data.Suppliers.AddRange([Tradie(), supplier, Cleaners("B2")]);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 8, 1), 500m),
            Paid("E2", "S1", new DateTime(2025, 8, 1), 900m),
            Paid("E3", "B2", new DateTime(2024, 8, 1), 800m),
        ]);

        var report = TaxablePaymentsService.Build(data, 2026);

        Assert.Equal(["P1"], report.Payees.Select(p => p.SupplierId));
        Assert.Equal(500m, report.TotalGrossPaid);
    }

    [Fact]
    public void Build_TakesThePayersDetailsFromTheCompany()
    {
        var data = Company();

        var report = TaxablePaymentsService.Build(data, 2026);

        Assert.Equal("Harbour Builds", report.PayerName);
        Assert.Equal(GoodAbn, report.PayerAbn);
        Assert.Equal("Sydney", report.PayerAddress.City);
        Assert.Equal("Alex Harbour", report.ContactName);
        Assert.Equal("02 5550 1234", report.ContactPhone);
        Assert.Equal(new DateTime(2025, 7, 1), report.Start);
        Assert.Equal(new DateTime(2026, 6, 30), report.End);
    }

    [Fact]
    public void PayerAbn_FallsBackToTheGstRegistration()
    {
        var data = Company();
        data.Settings.Company.Abn = null;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "AU", AgencyId = "au-ato", IsHome = true, Number = "53 004 085 616"
        });

        Assert.Equal(OtherGoodAbn, TaxablePaymentsService.PayerAbn(data));

        data.Settings.Company.Abn = GoodAbn;
        Assert.Equal(GoodAbn, TaxablePaymentsService.PayerAbn(data));
    }

    [Fact]
    public void Flags_MissingOrWrongAbnAddressAndSurname()
    {
        var noAbn = new TaxablePaymentsPayee { Kind = ContractorKind.Business, Address = Cleaners().Address };
        var badAbn = new TaxablePaymentsPayee { Kind = ContractorKind.Business, Abn = BadAbn, Address = Cleaners().Address };
        var noAddress = new TaxablePaymentsPayee { Kind = ContractorKind.Business, Abn = GoodAbn, Address = new() { Street = "1 George St" } };
        var noSurname = new TaxablePaymentsPayee { Kind = ContractorKind.Person, Abn = GoodAbn, GivenName = "Sam", Address = Tradie().Address };
        var complete = new TaxablePaymentsPayee { Kind = ContractorKind.Person, Abn = GoodAbn, Surname = "Nguyen", Address = Tradie().Address };

        Assert.Equal([TaxablePaymentsFlag.NoAbn], TaxablePaymentsService.Flags(noAbn));
        Assert.Equal([TaxablePaymentsFlag.BadAbn], TaxablePaymentsService.Flags(badAbn));
        Assert.Equal([TaxablePaymentsFlag.NoAddress], TaxablePaymentsService.Flags(noAddress));
        Assert.Equal([TaxablePaymentsFlag.NoSurname], TaxablePaymentsService.Flags(noSurname));
        Assert.Empty(TaxablePaymentsService.Flags(complete));
    }

    [Fact]
    public void Build_KeepsAContractorWithNoAbnOnTheReport()
    {
        var data = Company();
        var noAbn = Cleaners();
        noAbn.TaxNumber = string.Empty;
        data.Suppliers.Add(noAbn);
        data.Expenses.Add(Paid("E1", "B1", new DateTime(2025, 8, 1), 500m));

        var payee = TaxablePaymentsService.Build(data, 2026).Payees.Single();

        Assert.Equal(string.Empty, payee.Abn);
        Assert.Contains(TaxablePaymentsFlag.NoAbn, TaxablePaymentsService.Flags(payee));
    }

    [Theory]
    [InlineData("51 824 753 556", true)]
    [InlineData("53004085616", true)]
    [InlineData("53004085617", false)]
    [InlineData("5182475355", false)]
    [InlineData("", false)]
    public void IsAbn_FollowsTheAtoCheck(string typed, bool valid)
    {
        Assert.Equal(valid, ContractorDetails.IsAbn(ContractorDetails.NormalizeAbn(typed)));
    }

    [Fact]
    public void AbnHelpers_CleanCheckAndGroupTheNumber()
    {
        Assert.Equal(GoodAbn, ContractorDetails.NormalizeAbn("ABN 51 824 753 556"));
        Assert.Equal("51 824 753 556", ContractorDetails.FormatAbn(GoodAbn));
        Assert.Equal(TaxNumberIssue.Missing, ContractorDetails.CheckAbn(string.Empty));
        Assert.Equal(TaxNumberIssue.BadAbn, ContractorDetails.CheckAbn(BadAbn));
        Assert.Equal(TaxNumberIssue.None, ContractorDetails.CheckAbn(GoodAbn));
    }

    [Fact]
    public void Csv_HasOneRowPerContractorInWholeDollars()
    {
        var data = Company();
        data.Suppliers.AddRange([Tradie(), Cleaners()]);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 8, 1), 1100.75m, 100.07m),
            Paid("E2", "B1", new DateTime(2025, 8, 1), 2200m, 200m),
        ]);

        var lines = TaxablePaymentsService.Csv(TaxablePaymentsService.Build(data, 2026))
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.StartsWith("ABN,Payee type,Business name,Surname,First given name,Other given names,", lines[0]);
        Assert.Equal("51 824 753 556,Individual,,Nguyen,Sam,Alex,1 George St,Parramatta,NSW,2150,0412 345 678,1100,100,0", lines[1]);
        Assert.Equal("53 004 085 616,Business,Sparkle Clean Pty Ltd,,,,9 Queen St,Brisbane,QLD,4000,,2200,200,0", lines[2]);
    }

    [Fact]
    public void Pdf_Renders()
    {
        var data = Company();
        var noAbn = Cleaners("B2");
        noAbn.TaxNumber = string.Empty;
        noAbn.Address = new();
        data.Suppliers.AddRange([Tradie(), Cleaners(), noAbn]);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 8, 1), 1100m, 100m),
            Paid("E2", "B1", new DateTime(2025, 8, 1), 2200m, 200m),
            Paid("E3", "B2", new DateTime(2025, 8, 1), 300m),
        ]);

        Assert.NotEmpty(TaxablePaymentsPdfRenderer.Render(TaxablePaymentsService.Build(data, 2026)));
    }

    [Fact]
    public void APersonWithNoNameOnTheSupplierForm_GoesUnderTheSupplierName()
    {
        var data = Company();
        var unnamed = Tradie();
        unnamed.Name = "ABC Cleaning";
        unnamed.TaxGivenName = string.Empty;
        unnamed.TaxSurname = string.Empty;
        data.Suppliers.Add(unnamed);
        data.Expenses.Add(Paid("E1", "P1", new DateTime(2025, 8, 1), 500m));

        var report = TaxablePaymentsService.Build(data, 2026);
        var lines = TaxablePaymentsService.Csv(report).Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("ABC Cleaning", TaxablePaymentsPdfRenderer.PayeeName(report.Payees.Single()));
        Assert.StartsWith("51 824 753 556,Individual,ABC Cleaning,,,,1 George St,", lines[1]);
        Assert.Equal("Nguyen, Sam Alex", TaxablePaymentsPdfRenderer.PayeeName(TaxablePaymentsService.Build(Paying(Tradie()), 2026).Payees.Single()));
    }

    [Fact]
    public void Build_SaysTheReportIsWaitingWhileAPaymentHasNoExchangeRate()
    {
        var data = Company();
        data.Suppliers.AddRange([Tradie(), Cleaners()]);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 8, 1), 500m),
            Paid("E2", "P1", new DateTime(2025, 9, 1), 2000m, currency: "USD"),
            Paid("E3", "B1", new DateTime(2025, 9, 1), 800m, currency: "USD"),
        ]);

        var priorRates = RatesInstance.GetValue(null);
        RatesInstance.SetValue(null, new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new NoRatesHandler())));
        try
        {
            var report = TaxablePaymentsService.Build(data, 2026);
            var tradie = report.Payees.Single(p => p.SupplierId == "P1");
            var cleaners = report.Payees.Single(p => p.SupplierId == "B1");

            Assert.Equal((500m, 1), (tradie.GrossPaid, tradie.PendingPayments));
            Assert.Equal((0m, 1), (cleaners.GrossPaid, cleaners.PendingPayments));
            Assert.True(report.IsWaitingOnRates);
        }
        finally
        {
            RatesInstance.SetValue(null, priorRates);
        }

        Assert.False(TaxablePaymentsService.Build(Paying(Tradie()), 2026).IsWaitingOnRates);
    }

    [Fact]
    public void Build_LeavesOutContractorsWhoseRefundsCancelOrPassWhatTheyWerePaid()
    {
        var data = Company();
        data.Suppliers.AddRange([Tradie(), Cleaners()]);
        // A return's refund is a supplier credit, an expense below zero dated on the day of the return.
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2025, 6, 1), 1100m, 100m),
            Paid("E2", "P1", new DateTime(2025, 7, 5), -1100m, -100m),
            Paid("E3", "B1", new DateTime(2025, 8, 1), 550m, 50m),
            Paid("E4", "B1", new DateTime(2025, 8, 20), -550m, -50m),
        ]);

        var report = TaxablePaymentsService.Build(data, 2026);

        Assert.Empty(report.Payees);
        Assert.Equal(["P1"], report.RefundedMoreThanPaid.Select(p => p.SupplierId));
        Assert.Equal(0m, report.TotalGrossPaid);
        Assert.Equal(1100m, TaxablePaymentsService.Build(data, 2025).Payees.Single().GrossPaid);
    }

    [Theory]
    [InlineData("Canada", false)]
    [InlineData("United States", false)]
    [InlineData("Australia", true)]
    [InlineData("AU", true)]
    public void IsAustralia_OnlyForAustralianCompanies(string country, bool expected)
    {
        Assert.Equal(expected, CraFormat.IsAustralia(country));
    }

    [Fact]
    public void CanadianSlips_StillCountTheCalendarYearBeforeTax()
    {
        var data = Company("Canada");
        data.Settings.Company.PayrollAccountNumber = "123456789RP0001";
        var contractor = Tradie();
        contractor.TaxNumber = "046454286";
        data.Suppliers.Add(contractor);
        data.Expenses.AddRange([
            Paid("E1", "P1", new DateTime(2026, 6, 30), 565m, 65m, "CAD"),
            Paid("E2", "P1", new DateTime(2026, 7, 1), 1130m, 130m, "CAD"),
        ]);

        var slip = T4AService.Build(data, 2026).Slips.Single();

        Assert.Equal(1500m, slip.Fees);
        Assert.Equal([2026], ContractorTotals.Years(data));
        Assert.Equal("046454286", ContractorDetails.Normalize("046 454 286", ContractorKind.Person, unitedStates: false));
    }

    [Fact]
    public void UsForms_StillLeaveOutCardPaymentsAndCountBeforeTax()
    {
        var data = Company("United States");
        data.Settings.Company.Ein = "123456789";
        var contractor = Tradie();
        contractor.TaxNumber = "123456789";
        data.Suppliers.Add(contractor);
        var byCheck = Paid("E1", "P1", new DateTime(2026, 6, 30), 2200m, 200m, "USD");
        byCheck.PaymentMethod = PaymentMethod.Check;
        byCheck.TotalUSD = 2200m;
        byCheck.TaxAmountUSD = 200m;
        var byCard = Paid("E2", "P1", new DateTime(2026, 7, 1), 5000m, 0m, "USD");
        byCard.PaymentMethod = PaymentMethod.CreditCard;
        byCard.TotalUSD = 5000m;
        data.Expenses.AddRange([byCheck, byCard]);

        var form = Form1099NecService.Build(data, 2026).Slips.Single();

        Assert.Equal(2000m, form.Compensation);
        Assert.Equal(TaxNumberIssue.None, ContractorDetails.Check("123456789", ContractorKind.Person, unitedStates: true));
    }

    private static readonly PropertyInfo RatesInstance =
        typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;

    private sealed class NoRatesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "base": "USD", "rates": {} }""", Encoding.UTF8, "application/json")
            });
    }

    private sealed class NoDiskPlatform : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => Path.GetTempPath();
        public string GetCachePath() => Path.GetTempPath();
        public void EnsureDirectoryExists(string path) { }
        public bool SupportsFileSystem => false;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}

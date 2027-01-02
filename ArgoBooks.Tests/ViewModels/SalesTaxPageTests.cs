using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Sales Tax page and its filing form: filing a period, taking it back, and books changed after filing.</summary>
public class SalesTaxPageTests : ModalViewModelTestBase, IDisposable
{
    private readonly Func<SalesTaxRulesUpdateService> _priorUpdater = SalesTaxRulesUpdateService.Updater;

    // Opening the page checks the server for rules, so every test answers that from a fake one.
    public SalesTaxPageTests() =>
        SalesTaxRulesUpdateService.Updater = () => new SalesTaxRulesUpdateService(Rules, new CountingHandler());

    void IDisposable.Dispose()
    {
        SalesTaxRulesUpdateService.Updater = _priorUpdater;
        Dispose();
    }

    // A sale three months back with 13 tax, so its quarter has ended and is waiting to be filed.
    private Revenue Sale()
    {
        Company.Settings.Localization.Currency = "USD";
        var sale = new Revenue
        {
            Id = "SAL-1", Date = DateTime.Today.AddMonths(-4), OriginalCurrency = "USD",
            Amount = 100m, TaxAmount = 13m, Total = 113m, TotalUSD = 113m, PaymentStatus = RevenuePaymentStatus.Paid,
            LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100m }]
        };
        Company.Revenues.Add(sale);
        return sale;
    }

    private static SalesTaxPeriodRow Waiting(SalesTaxPageViewModel page) =>
        page.Periods.Single(p => p.CanFile && p.Amounts.Owed != 0);

    [Fact]
    public void FilingAPeriod_SavesTheReturn_AndUndoTakesItBack()
    {
        Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();

        modals.OpenFileModal(Waiting(page));
        modals.ConfirmationNumber = "  ABC-123 ";
        modals.ConfirmFileCommand.Execute(null);

        var filing = Assert.Single(Company.SalesTaxFilings);
        Assert.Equal(13m, filing.Amount);
        Assert.Equal("ABC-123", filing.ConfirmationNumber);
        Assert.Null(Company.Settings.Company.SalesTaxFrequency);
        Assert.False(modals.IsFileModalOpen);

        Undo();
        Assert.Empty(Company.SalesTaxFilings);

        Redo();
        Assert.Single(Company.SalesTaxFilings);
        page.Cleanup();
    }

    [Fact]
    public void BooksChangedAfterFiling_ShowOnTheFiledPeriod()
    {
        var sale = Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();
        modals.OpenFileModal(Waiting(page));
        modals.ConfirmFileCommand.Execute(null);
        page.Cleanup();

        sale.TaxAmount = 15m;
        sale.Total = 115m;
        sale.TotalUSD = 115m;

        var reopened = new SalesTaxPageViewModel();
        var filed = reopened.Periods.Single(p => p.IsFiled);
        Assert.Equal(13m, filed.Amounts.Owed);
        Assert.Equal(2m, filed.ChangedBy);
        Assert.Contains("2.00", reopened.OwedNow);
        reopened.Cleanup();
    }

    [Fact]
    public void TakingBackAFiling_OwesThePeriodAgain()
    {
        Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();
        modals.OpenFileModal(Waiting(page));
        modals.ConfirmFileCommand.Execute(null);

        modals.RemoveFiling(Company.SalesTaxFilings.Single());

        Assert.Empty(Company.SalesTaxFilings);
        Undo();
        Assert.Single(Company.SalesTaxFilings);
        page.Cleanup();
    }

    [Fact]
    public void ThePeriods_FollowTheHomeRegistrationsFrequencyAndTaxYear()
    {
        Sale();
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "r1", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Yearly, YearStartMonth = 4, IsHome = true
        });

        var page = new SalesTaxPageViewModel();

        Assert.NotEmpty(page.Periods);
        Assert.All(page.Periods, p => Assert.Equal(SalesTaxFrequency.Yearly, p.Frequency));
        Assert.All(page.Periods, p => Assert.Equal(4, p.Period.Start.Month));
        page.Cleanup();
    }

    [Fact]
    public void AfterAMove_EachRegistrationKeepsItsOwnFrequency_AndTheNewHomeComesFirst()
    {
        Sale();
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "cra", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Quarterly, IsHome = false
        });
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "tx", Country = "US", AgencyId = "us-tx", Frequency = SalesTaxFrequency.Monthly, IsHome = true
        });

        var page = new SalesTaxPageViewModel();

        Assert.Equal(["tx", "cra"], page.Groups.Select(g => g.Registration.Id));
        Assert.All(page.Groups[0].Rows, p => Assert.Equal(SalesTaxFrequency.Monthly, p.Frequency));
        Assert.All(page.Groups[1].Rows, p => Assert.Equal(SalesTaxFrequency.Quarterly, p.Frequency));
        page.Cleanup();
    }

    [Fact]
    public void APeriodWithNoTax_HasNothingToPay_AndIsNotChased()
    {
        Company.Settings.Localization.Currency = "USD";
        Company.Revenues.Add(new Revenue
        {
            Id = "SAL-1", Date = DateTime.Today.AddMonths(-4), OriginalCurrency = "USD", Amount = 100m, Total = 100m, TotalUSD = 100m,
            PaymentStatus = RevenuePaymentStatus.Paid
        });

        var page = new SalesTaxPageViewModel();

        Assert.DoesNotContain(page.Periods, p => p.Status is "Due" or "Overdue");
        Assert.Contains(page.Periods, p => p.Status == "Nothing to pay" && !p.CanFile);
        page.Cleanup();
    }

    [Fact]
    public void APaymentDateBeforeThePeriodEnds_IsRefused()
    {
        Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();
        var row = Waiting(page);
        modals.OpenFileModal(row);

        modals.PaidOn = row.Period.End;
        modals.ConfirmFileCommand.Execute(null);

        Assert.NotEmpty(modals.PaidOnError);
        Assert.Empty(Company.SalesTaxFilings);
        Assert.True(modals.IsFileModalOpen);
        page.Cleanup();
    }

    [Fact]
    public void TakingBackAMatchedFiling_UnmatchesItsBankLine_AndUndoMatchesItAgain()
    {
        Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();
        modals.OpenFileModal(Waiting(page));
        modals.ConfirmFileCommand.Execute(null);
        var filing = Company.SalesTaxFilings.Single();
        var line = new ArgoBooks.Core.Models.BankMatching.BankStatementLine
        {
            Id = "L1", Amount = -13m, MatchStatus = BankLineMatchStatus.Matched,
            MatchedRecordType = BookRecordType.SalesTaxFiling, MatchedRecordId = filing.Id
        };
        Company.BankImportSessions.Add(new ArgoBooks.Core.Models.BankMatching.BankImportSession { Lines = [line] });

        modals.RemoveFiling(filing);
        Assert.Null(line.MatchedRecordId);

        Undo();
        Assert.Equal(filing.Id, line.MatchedRecordId);
        Assert.Equal(BankLineMatchStatus.Matched, line.MatchStatus);
        page.Cleanup();
    }

    [Fact]
    public void UnlockAndLock_FlipTheFlag_AndUndo()
    {
        Sale();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();
        modals.OpenFileModal(Waiting(page));
        modals.ConfirmFileCommand.Execute(null);
        var filing = Company.SalesTaxFilings.Single();
        Assert.False(filing.Unlocked);

        modals.Unlock(filing);
        Assert.True(filing.Unlocked);
        modals.Lock(filing);
        Assert.False(filing.Unlocked);

        Undo();
        Assert.True(filing.Unlocked);
        Undo();
        Assert.False(filing.Unlocked);
        Redo();
        Assert.True(filing.Unlocked);
        page.Cleanup();
    }

    [Fact]
    public void FileUnlockLockAndUndo_AreNeverPutBack()
    {
        Sale();
        var messages = new List<string>();
        using var guard = new ArgoBooks.Services.FiledPeriodGuard(App.UndoRedoManager, () => Company, messages.Add);
        guard.Rebaseline();
        var page = new SalesTaxPageViewModel();
        var modals = new SalesTaxModalsViewModel();

        modals.OpenFileModal(Waiting(page));
        modals.ConfirmFileCommand.Execute(null);
        var filing = Assert.Single(Company.SalesTaxFilings);
        modals.Unlock(filing);
        modals.Lock(filing);
        Assert.False(filing.Unlocked);

        Undo();
        Assert.True(filing.Unlocked);
        Undo();
        Assert.False(filing.Unlocked);
        Undo();
        Assert.Empty(Company.SalesTaxFilings);

        Redo();
        Assert.Single(Company.SalesTaxFilings);
        Redo();
        Assert.True(filing.Unlocked);
        Redo();
        Assert.False(filing.Unlocked);

        Assert.Empty(messages);
        page.Cleanup();
    }

    #region Per registration

    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly DateTime Q1Start = new(2027, 1, 1);

    private static TaxRegistration Registration(string country, string agencyId, bool home = true) =>
        new() { Id = agencyId + "-reg", Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly, IsHome = home };

    private void Use(CompanyData data)
    {
        Company.Settings.Company.Country = data.Settings.Company.Country;
        Company.Settings.Company.ProvinceState = data.Settings.Company.ProvinceState;
        Company.Settings.Localization.Currency = data.Settings.Localization.Currency;
        Company.Settings.Company.SalesTaxRegistrations.AddRange(data.Settings.Company.SalesTaxRegistrations);
        Company.Revenues.AddRange(data.Revenues);
        Company.Expenses.AddRange(data.Expenses);
        Company.Assets.AddRange(data.Assets);
    }

    // A BC sale of 100.00 in January 2027 with 5.00 GST owed to CRA and 7.00 PST owed to BC.
    private (TaxRegistration Cra, TaxRegistration Bc) BcCompany()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        TaxRegistration bc = Registration("CA", "ca-bc");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "BC", "CAD", cra, bc);
        SalesTaxSchemesTests.Sale(data, Rules, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15), "CAD");
        Use(data);
        return (cra, bc);
    }

    private static SalesTaxPageViewModel Page(DateTime today) => new(Rules, () => today);

    [Fact]
    public void UsCompanyWithoutAState_IsAskedForItsState_UntilItHasOne()
    {
        Company.Settings.Company.Country = "United States";
        var rules = SalesTaxRulesService.BuiltInOnly();

        Assert.True(new SalesTaxPageViewModel(rules, () => new DateTime(2027, 6, 15)).NeedsState);

        Company.Settings.Company.ProvinceState = "TX";
        Assert.False(new SalesTaxPageViewModel(rules, () => new DateTime(2027, 6, 15)).NeedsState);
    }

    [Fact]
    public void OregonCompany_IsNotAskedForItsState_AndHasNoNote()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.ProvinceState = "OR";

        var page = new SalesTaxPageViewModel(SalesTaxTestRules.Service("US"), () => new DateTime(2027, 6, 15));

        Assert.False(page.NeedsState);
        Assert.False(page.HasHomeNote);
        page.Cleanup();
    }

    [Fact]
    public void NevadaCompany_ShowsTheUncheckedNote_AndIsNotAskedForItsState()
    {
        Company.Settings.Company.Country = "United States";
        Company.Settings.Company.ProvinceState = "Nevada";

        var page = new SalesTaxPageViewModel(SalesTaxTestRules.UsWithout("NV"), () => new DateTime(2027, 6, 15));

        Assert.False(page.NeedsState);
        Assert.True(page.HasHomeNote);
        Assert.Equal("Argo Books hasn't checked Nevada's rules. Confirm this amount before you file.", page.HomeNote);
        page.Cleanup();
    }

    [Fact]
    public void TheUnregisteredList_ShowsTaxCollectedForAStateWithoutARegistration()
    {
        var rules = SalesTaxTestRules.Service("US");
        Use(SalesTaxSchemesTests.Company("United States", "TX", "USD", Registration("US", "us-tx")));
        var sale = SalesTaxSchemesTests.Sale(Company, rules, "US:ca", 100.00m, new DateTime(2027, 3, 1), "USD");
        sale.SupplyPlace = new SupplyPlace { Country = "US", Region = "CA" };

        var page = new SalesTaxPageViewModel(rules, () => new DateTime(2027, 6, 15));

        var place = Assert.Single(page.UnregisteredPlaces);
        Assert.True(place.HasTax);
        Assert.Contains("7.25", place.TaxText);
        page.Cleanup();
    }

    private static SalesTaxPeriodRow Q1Of(SalesTaxPageViewModel page, TaxRegistration reg) =>
        page.Groups.Single(g => g.Registration.Id == reg.Id).Rows.Single(r => r.Period.Start == Q1Start);

    [Fact]
    public async Task TheSampleCompany_ShowsEachRegistration_WithItsPastReturnsFiled()
    {
        var sample = await ArgoBooks.Tests.Services.SampleCompanyTaxCodeTests.BuildAsync(Rules);
        SampleCompanyService.TimeShiftSampleData(sample);
        SampleCompanyService.FileSampleReturns(sample, DateTime.Today, "CAD", (usd, _) => usd, Rules);
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(sample));

        var page = Page(DateTime.Today);

        Assert.Equal(sample.Settings.Company.SalesTaxRegistrations.Select(r => r.Id), page.Groups.Select(g => g.Registration.Id));
        Assert.Equal(["Canada Revenue Agency", "British Columbia Ministry of Finance"], page.Groups.Select(g => g.AgencyName));
        Assert.False(page.HasHomeNote);
        var filed = page.Groups.SelectMany(g => g.Rows).Where(r => r.IsFiled).ToList();
        Assert.Equal(sample.SalesTaxFilings.Count, filed.Count);
        Assert.True(page.Groups[0].Rows.Count(r => r.IsFiled) >= 2);
        Assert.Contains(page.Groups[1].Rows, r => r.IsFiled);
        Assert.All(filed, r =>
        {
            Assert.False(r.HasChanged);
            Assert.False(r.IsLocked);
        });
        page.Cleanup();
    }

    [Fact]
    public void AnOlderMexicoRegistration_ShowsCashBasisOnThePage()
    {
        TaxRegistration sat = Registration("MX", "mx-sat");
        Use(SalesTaxSchemesTests.Company("Mexico", null, "MXN", sat));

        var page = new SalesTaxPageViewModel(SalesTaxTestRules.Service("MX"), () => new DateTime(2027, 6, 15));

        Assert.False(sat.CashBasis);
        Assert.Contains("Cash basis", page.Groups[0].Details);
        page.Cleanup();
    }

    [Fact]
    public void TheBcCompany_ShowsAGroupPerRegistration()
    {
        var (cra, bc) = BcCompany();

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(2, page.Groups.Count);
        Assert.Equal("Canada Revenue Agency", page.Groups[0].AgencyName);
        Assert.Equal("British Columbia Ministry of Finance", page.Groups[1].AgencyName);
        Assert.Contains("CAD", page.Groups[0].Details);
        Assert.Contains("Regular method", page.Groups[0].Details);
        Assert.Equal(5.00m, Q1Of(page, cra).Amounts.Owed);
        Assert.Equal(7.00m, Q1Of(page, bc).Amounts.Owed);
        Assert.Equal(new DateTime(2027, 4, 30), Q1Of(page, bc).Period.DueDate);
        Assert.False(page.HasHomeNote);
        Assert.False(page.HasUnregistered);
        page.Cleanup();
    }

    [Fact]
    public void FilingCraQ1_LeavesBcQ1Open()
    {
        var (cra, bc) = BcCompany();
        var page = Page(new DateTime(2027, 6, 15));
        var modals = new SalesTaxModalsViewModel(Rules);

        modals.OpenFileModal(Q1Of(page, cra));
        modals.PaidOn = new DateTimeOffset(new DateTime(2027, 4, 20));
        modals.ConfirmFileCommand.Execute(null);

        var filing = Assert.Single(Company.SalesTaxFilings);
        Assert.Equal([cra.Id], filing.RegistrationIds);
        Assert.Equal(5.00m, filing.Owed);
        Assert.Equal("CAD", filing.Currency);
        Assert.Equal("regular", filing.FilingMethodId);
        Assert.Equal(5.00m, Assert.Single(filing.Parts).Collected);
        Assert.Equal(new DateTime(2027, 4, 30), filing.DueDate);

        page.Cleanup();
        page = Page(new DateTime(2027, 6, 15));
        Assert.True(Q1Of(page, cra).IsFiled);
        Assert.False(Q1Of(page, bc).IsFiled);
        Assert.True(Q1Of(page, bc).CanFile);
        Assert.Equal(7.00m, Q1Of(page, bc).Amounts.Owed);

        Undo();
        Assert.Empty(Company.SalesTaxFilings);
        page.Cleanup();
    }

    [Fact]
    public void TheEgyptCompany_ShowsTheNote_AndNoDueDates()
    {
        TaxRegistration egypt = new() { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        Use(SalesTaxSchemesTests.Company("Egypt", null, "EGP", egypt));
        Company.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2027, 2, 10), OriginalCurrency = "EGP", Subtotal = 1000m, Total = 1140m, TotalUSD = 1140m,
            TaxAmount = 140m, TaxAmountUSD = 140m, TaxCodeId = "custom:tax-14",
            TaxParts = [new RecordedTaxPart { AgencyId = "custom:EG", PartId = "custom:tax-14", Name = "Tax", Percent = 14m, Taxable = 1000m, Amount = 140m }]
        });

        var page = Page(new DateTime(2027, 6, 15));

        Assert.True(page.HasHomeNote);
        Assert.Equal("Argo Books hasn't checked Egypt's rules. Confirm this amount before you file.", page.HomeNote);
        var group = Assert.Single(page.Groups);
        Assert.False(group.HasNote);
        Assert.All(group.Rows, r => Assert.Null(r.Period.DueDate));
        Assert.All(group.Rows, r => Assert.Equal(string.Empty, r.DueFormatted));
        Assert.Equal(140.00m, Q1Of(page, egypt).Amounts.Owed);
        page.Cleanup();
    }

    [Fact]
    public void ARegistrationInACountryWithoutRules_ShowsTheNoteInItsGroup()
    {
        var (cra, _) = BcCompany();
        TaxRegistration egypt = new() { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly };
        Company.Settings.Company.SalesTaxRegistrations.Add(egypt);

        var page = Page(new DateTime(2027, 6, 15));

        Assert.False(page.HasHomeNote);
        Assert.False(page.Groups.Single(g => g.Registration.Id == cra.Id).HasNote);
        var group = page.Groups.Single(g => g.Registration.Id == "eg");
        Assert.True(group.HasNote);
        Assert.Equal("Argo Books hasn't checked Egypt's rules. Confirm this amount before you file.", group.Note);
        page.Cleanup();
    }

    [Fact]
    public void TheOldOneStopShop_AfterAMove_IsItsOwnGroupWithNoNote()
    {
        TaxRegistration egypt = new() { Id = "eg", Country = "EG", AgencyId = "custom:EG", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        TaxRegistration oss = new() { Id = "oss", Country = "ZZ", AgencyId = "zz-oss", IsOss = true, Frequency = SalesTaxFrequency.Quarterly, IsHome = false };
        Use(SalesTaxSchemesTests.Company("Egypt", null, "EGP", oss, egypt));

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(["eg", "oss"], page.Groups.Select(g => g.Registration.Id));
        Assert.Equal("One Stop Shop", page.Groups[1].AgencyName);
        Assert.False(page.Groups[1].HasNote);
        Assert.True(page.HasHomeNote);
        Assert.False(page.Groups[0].HasNote);
        page.Cleanup();
    }

    [Fact]
    public void TheUnregisteredList_ShowsSalesToYland()
    {
        Use(SalesTaxSchemesTests.Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax")));
        foreach (var id in new[] { "REV-1", "REV-2" })
        {
            Company.Revenues.Add(new Revenue
            {
                Id = id, Date = new DateTime(2027, 3, 1), OriginalCurrency = "EUR", Total = 6000.00m, TotalUSD = 6000.00m, TaxCodeId = "ZZ:none",
                SupplyPlace = new SupplyPlace { Country = "ZY" }
            });
        }

        var page = Page(new DateTime(2027, 6, 15));

        Assert.True(page.HasUnregistered);
        var place = Assert.Single(page.UnregisteredPlaces);
        Assert.Equal("ZY", place.Country);
        Assert.Contains("12,000.00", place.TotalText);
        Assert.False(string.IsNullOrEmpty(place.ThresholdText));
        page.Cleanup();

        // The bloc's threshold counts this or the last calendar year, so the sales drop off two years on.
        Assert.False(Page(new DateTime(2029, 6, 15)).HasUnregistered);
    }

    [Fact]
    public void QuickMethodQ1_OwesWhatTheSchemeSets()
    {
        (CompanyData data, TaxRegistration cra) = SalesTaxSchemesTests.QuickMethodCompany(Rules);
        Expense equipment = SalesTaxSchemesTests.Purchase(data, Rules, "CA:hst-on", 2000.00m, new DateTime(2027, 3, 1), "CAD");
        ExpenseAssetLink.Apply(data, equipment, null, null, true, AssetType.Equipment, 5m, rules: Rules);
        SalesTaxSchemesTests.Purchase(data, Rules, "CA:hst-on", 500.00m, new DateTime(2027, 3, 2), "CAD");
        Use(data);

        var page = Page(new DateTime(2027, 6, 15));
        var row = Q1Of(page, cra);

        Assert.Equal(621.40m, row.Amounts.Owed);
        Assert.Contains("621.40", row.OwedFormatted);
        Assert.Contains("Quick Method", page.Groups[0].Details);
        Assert.Contains(row.Parts, p => p.Name == "Owed on sales under the Quick Method");

        var modals = new SalesTaxModalsViewModel(Rules);
        modals.OpenFileModal(row);
        Assert.Contains("621.40", modals.NetText);
        modals.PaidOn = new DateTimeOffset(new DateTime(2027, 4, 20));
        modals.ConfirmFileCommand.Execute(null);

        var filing = Assert.Single(Company.SalesTaxFilings);
        Assert.Equal(621.40m, filing.Owed);
        Assert.Equal("quick", filing.FilingMethodId);
        page.Cleanup();
        page = Page(new DateTime(2027, 6, 15));
        Assert.True(Q1Of(page, cra).IsFiled);
        Assert.Equal(621.40m, Q1Of(page, cra).Amounts.Owed);
        Assert.False(Q1Of(page, cra).HasChanged);
        page.Cleanup();
    }

    [Fact]
    public void QuebecQuickMethod_LinesAddUpToTheReturn_BeforeAndAfterFiling()
    {
        UseNoExchangeRates();
        TaxRegistration rq = SalesTaxSchemesTests.Registration("CA", "ca-rq", "quick", "services");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "QC", "CAD", rq);
        SalesTaxSchemesTests.Sale(data, Rules, "CA:gst-qst", 10000.00m, new DateTime(2027, 2, 15), "CAD");
        SalesTaxSchemesTests.Purchase(data, Rules, "CA:gst-qst", 500.00m, new DateTime(2027, 3, 2), "CAD");
        Use(data);
        Company.Revenues.Add(new Revenue
        {
            Id = "REV-9", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD", Subtotal = 100m, Total = 113m, TotalUSD = 113m,
            TaxAmount = 13m, TaxAmountUSD = 13m
        });

        var page = Page(new DateTime(2027, 6, 15));
        var row = Q1Of(page, rq);

        Assert.Equal(4, row.Parts.Count);
        Assert.Equal(row.Amounts.Owed, row.Parts.Sum(p => p.Owed ?? 0m));

        var modals = new SalesTaxModalsViewModel(Rules);
        modals.OpenFileModal(row);
        modals.PaidOn = new DateTimeOffset(new DateTime(2027, 4, 20));
        modals.ConfirmFileCommand.Execute(null);
        page.Cleanup();

        page = Page(new DateTime(2027, 6, 15));
        row = Q1Of(page, rq);
        Assert.True(row.IsFiled);
        Assert.Equal(4, row.Parts.Count);
        Assert.Equal(Assert.Single(Company.SalesTaxFilings).Owed, row.Amounts.Owed);
        Assert.Equal(row.Amounts.Owed, row.Parts.Sum(p => p.Owed ?? 0m));
        page.Cleanup();
    }

    [Fact]
    public void AMissingRate_ShowsPendingInTheOwedCards()
    {
        Use(SalesTaxSchemesTests.Company("Zedland", null, "EUR", Registration("ZZ", "zz-tax")));
        SalesTaxSchemesTests.Sale(Company, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 2, 10), "EUR");
        SalesTaxSchemesTests.Sale(Company, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 5, 10), "EUR");
        Company.Settings.Localization.Currency = "CAD";

        // A service that knows no rates, so a euro return can't be shown in Canadian dollars.
        UseNoExchangeRates();
        RatesInstance.SetValue(null, new ExchangeRateService(new NoDiskPlatform(), new HttpClient(new NoRatesHandler())));

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal("EUR", Q1Of(page, page.Groups[0].Registration).Currency);
        Assert.Equal(CurrencyService.PendingMarker, page.OwedNow);
        Assert.Equal(CurrencyService.PendingMarker, page.ThisPeriodSoFar);
        page.Cleanup();
    }

    [Fact]
    public void ASaleWithoutParts_StillCounts_AndIsFiled()
    {
        // With no exchange rates the sale's US dollar tax counts one for one, whatever rates an earlier test left behind.
        UseNoExchangeRates();
        var (cra, bc) = BcCompany();
        Company.Revenues.Add(new Revenue
        {
            Id = "REV-9", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD", Subtotal = 100m, Total = 113m, TotalUSD = 113m,
            TaxAmount = 13m, TaxAmountUSD = 13m
        });

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(18.00m, Q1Of(page, cra).Amounts.Owed);
        Assert.Equal(7.00m, Q1Of(page, bc).Amounts.Owed);

        var modals = new SalesTaxModalsViewModel(Rules);
        modals.OpenFileModal(Q1Of(page, cra));
        modals.PaidOn = new DateTimeOffset(new DateTime(2027, 4, 20));
        modals.ConfirmFileCommand.Execute(null);

        Assert.Equal(18.00m, Assert.Single(Company.SalesTaxFilings).Owed);
        page.Cleanup();
        page = Page(new DateTime(2027, 6, 15));
        Assert.True(Q1Of(page, cra).IsFiled);
        Assert.False(Q1Of(page, cra).HasChanged);
        page.Cleanup();
    }

    [Fact]
    public void AReturnFiledForTwoRegistrations_ComparesWithBoth()
    {
        var (cra, bc) = BcCompany();
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = Q1Start, PeriodEnd = new DateTime(2027, 3, 31),
            PaidDate = new DateTime(2027, 4, 20), Currency = "CAD", Collected = 12.00m, RegistrationIds = [cra.Id, bc.Id]
        });

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(12.00m, Q1Of(page, cra).Amounts.Owed);
        Assert.False(Q1Of(page, cra).HasChanged);
        Assert.False(Q1Of(page, bc).HasChanged);
        Assert.Contains("0.00", page.OwedNow);
        page.Cleanup();
    }

    [Fact]
    public void ARefundDue_ShowsOnTheCardAsARefund_NotANegative()
    {
        BcCompany();
        SalesTaxSchemesTests.Purchase(Company, Rules, "CA:gst", 1000.00m, new DateTime(2027, 2, 1), "CAD");

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(CurrencyService.Format(38.00m), page.OwedNow);
        Assert.Equal("Refund due, 2 periods to file", page.OwedNowDetail);
        page.Cleanup();
    }

    [Fact]
    public void PaidThisYear_CountsPayments_AndNamesRefundsApart()
    {
        BcCompany();
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-001", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = new DateTime(2026, 10, 1), PeriodEnd = new DateTime(2026, 12, 31),
            PaidDate = new DateTime(2027, 1, 20), Currency = "CAD", Collected = 12.00m
        });
        Company.SalesTaxFilings.Add(new SalesTaxFiling
        {
            Id = "STX-002", Frequency = SalesTaxFrequency.Quarterly, PeriodStart = Q1Start, PeriodEnd = new DateTime(2027, 3, 31),
            PaidDate = new DateTime(2027, 4, 20), Currency = "CAD", Collected = 10.00m, ClaimedBack = 40.00m
        });

        var page = Page(new DateTime(2027, 6, 15));

        Assert.Equal(CurrencyService.Format(12.00m), page.PaidThisYear);
        Assert.Equal($"{CurrencyService.Format(30.00m)} refunded to you", page.PaidThisYearDetail);
        page.Cleanup();
    }

    [Fact]
    public void DashboardBanner_NamesTheRegistration()
    {
        var (cra, _) = BcCompany();
        Company.SalesTaxFilings.Add(SalesTaxReturns.NewFiling(Company, cra,
            new SalesTaxPeriods.Period(Q1Start, new DateTime(2027, 3, 31), new DateTime(2027, 4, 30)), Rules));
        Company.SalesTaxFilings[0].Id = "STX-001";
        Company.SalesTaxFilings[0].PaidDate = new DateTime(2027, 4, 10);

        var text = DashboardPageViewModel.SalesTaxBannerText(Company, new DateTime(2027, 4, 20), Rules);

        Assert.Equal($"British Columbia Ministry of Finance Q1 2027 is due {DateFormatService.Format(new DateTime(2027, 4, 30))}.", text);
    }

    [Fact]
    public async Task TheRulesCheck_RunsOncePerCompanyOpen_AndOncePerPageOpen()
    {
        var handler = new CountingHandler();
        var prior = SalesTaxRulesUpdateService.Updater;
        SalesTaxRulesUpdateService.Updater = () => new SalesTaxRulesUpdateService(Rules, handler);
        var path = Path.Combine(Path.GetTempPath(), $"argo-st-{Guid.NewGuid():N}.argo");
        var platform = new ArgoBooks.Tests.Services.Payroll.Us.Rates.UsCachePlatformService(Path.Combine(Path.GetTempPath(), $"argo-st-{Guid.NewGuid():N}"));
        var footer = new FooterService();
        using var manager = new CompanyManager(new FileService(new CompressionService(), footer), new GlobalSettingsService(platform), footer);
        try
        {
            await manager.CreateCompanyAsync(path, "Maple", companyInfo: new ArgoBooks.Core.Models.CompanyInfo { Country = "Canada" });
            await SalesTaxRulesUpdateService.LastCheck;
            var beforeOpen = handler.Count;
            await manager.CloseCompanyAsync();

            Assert.True(await manager.OpenCompanyAsync(path));
            await SalesTaxRulesUpdateService.LastCheck;
            Assert.Equal(beforeOpen + 1, handler.Count);
            Assert.EndsWith("/CA.json.gz", handler.LastUrl);

            Company.Settings.Company.Country = "Canada";
            var page = Page(new DateTime(2027, 6, 15));
            await SalesTaxRulesUpdateService.LastCheck;
            Assert.Equal(beforeOpen + 2, handler.Count);
            page.Cleanup();
        }
        finally
        {
            SalesTaxRulesUpdateService.Updater = prior;
            await manager.CloseCompanyAsync();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task TheRulesCheck_ChecksEachRegistrationsCountry_AndSkipsOneStillRunning()
    {
        var handler = new CountingHandler { Hold = new TaskCompletionSource() };
        var prior = SalesTaxRulesUpdateService.Updater;
        SalesTaxRulesUpdateService.Updater = () => new SalesTaxRulesUpdateService(Rules, handler);
        try
        {
            await SalesTaxRulesUpdateService.LastCheck;
            BcCompany();
            Company.Settings.Company.SalesTaxRegistrations.Add(Registration("ZZ", "zz-tax", home: false));

            SalesTaxRulesUpdateService.CheckForUpdates(Company);
            var first = SalesTaxRulesUpdateService.LastCheck;
            SalesTaxRulesUpdateService.CheckForUpdates(Company);
            handler.Hold.SetResult();
            await first;
            await SalesTaxRulesUpdateService.LastCheck;

            Assert.Equal(["CA", "ZB", "ZZ"], handler.Codes.Order());
        }
        finally
        {
            SalesTaxRulesUpdateService.Updater = prior;
        }
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly List<string> _urls = [];

        public TaskCompletionSource? Hold { get; init; }

        public int Count { get { lock (_urls) return _urls.Count; } }

        public string LastUrl { get { lock (_urls) return _urls[^1]; } }

        public List<string> Codes { get { lock (_urls) return _urls.Select(u => u[(u.LastIndexOf('/') + 1)..].Replace(".json.gz", "")).ToList(); } }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (_urls) _urls.Add(request.RequestUri!.ToString());
            if (Hold != null) await Hold.Task;
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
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

    #endregion
}

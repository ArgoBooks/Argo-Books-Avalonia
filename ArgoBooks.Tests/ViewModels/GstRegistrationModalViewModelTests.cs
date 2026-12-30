using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Validation;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Edit Company's India section and the GST registration window, on the sample company: Anil Deshmukh, trading as
/// Deshmukh Home Furnishings, PAN AKXPD4821M, GSTIN 27AKXPD4821M1ZM, registered from 1 July 2019, filing monthly,
/// with ₹2,40,00,000 of turnover in 2025-26.
/// </summary>
public class GstRegistrationModalViewModelTests
{
    private const string Pan = "AKXPD4821M";
    private const string Gstin = "27AKXPD4821M1ZM";
    private const decimal Turnover = 2_40_00_000m;

    private static TaxRegistration? Save(GstRegistrationModalViewModel vm)
    {
        TaxRegistration? saved = null;
        vm.Saved += (_, r) => saved = r;
        vm.SaveCommand.Execute(null);
        return saved;
    }

    [Fact(DisplayName = "The sample GSTIN checks out: Maharashtra, the company's own PAN, and its check digit")]
    public void Gstin_CheckLine()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, "Deshmukh Home Furnishings", Turnover);

        vm.Gstin = Gstin;

        Assert.Equal("Maharashtra (27) · PAN AKXPD4821M · check digit OK", vm.GstinCheck);
        Assert.Null(vm.GstinError);
        Assert.Equal("Deshmukh Home Furnishings", vm.TradeName);
        Assert.Equal("Your turnover is under ₹5 crore, so you don't need e-invoices, and 4-digit HSN codes are enough.", vm.TurnoverNote);
    }

    [Theory(DisplayName = "A GSTIN that doesn't check out names its problem")]
    [InlineData("27AKXPD4821M1Z", IndianIds.GstinLengthMessage)]
    [InlineData("41AKXPD4821M1ZM", IndianIds.GstinStateCodeMessage)]
    [InlineData("27AKXPD4821M1ZA", IndianIds.GstinCheckCharacterMessage)]
    public void Gstin_Errors(string gstin, string message)
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);

        vm.Gstin = gstin;

        Assert.Null(vm.GstinCheck);
        Assert.Equal(message, vm.GstinError);
        Assert.Null(Save(vm));
        Assert.True(vm.IsOpen);
        Assert.Equal(message, vm.Error);
    }

    [Fact(DisplayName = "A GSTIN built on another PAN names the company's own PAN")]
    public void Gstin_NotYourPan()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);

        vm.Gstin = "27AAJFC8821P1ZT";

        Assert.Equal("Characters 3 to 12 should be your PAN, AKXPD4821M.", vm.GstinError);
    }

    [Fact(DisplayName = "Save stores the GSTIN as the registration's number, regular and monthly, with the window's own details")]
    public void Save_Regular()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, "Deshmukh Home Furnishings", Turnover);
        vm.Gstin = "27akxpd4821m1zm";
        vm.LegalName = "Anil Deshmukh";
        vm.RegisteredFrom = new DateTimeOffset(2019, 7, 1, 0, 0, 0, TimeSpan.Zero);
        vm.LutArn = "ad270326012345x";

        var saved = Save(vm)!;

        Assert.Equal(Gstin, saved.Number);
        Assert.Equal("IN", saved.Country);
        Assert.Equal(IndiaCompany.GstAgencyId, saved.AgencyId);
        Assert.Equal("regular", saved.FilingMethodId);
        Assert.Equal(SalesTaxFrequency.Monthly, saved.Frequency);
        Assert.Equal(4, saved.YearStartMonth);
        Assert.Null(saved.SchemeOption);
        Assert.Equal("Anil Deshmukh", saved.India!.LegalName);
        Assert.Equal("Deshmukh Home Furnishings", saved.India.TradeName);
        Assert.Equal(new DateTime(2019, 7, 1), saved.India.RegisteredFrom);
        Assert.False(saved.India.PaysSelfAssessed);
        Assert.Equal("AD270326012345X", IndiaCompany.LutFor(saved, DateTime.Today));
        Assert.False(vm.IsOpen);
    }

    [Fact(DisplayName = "CGST Act s.10: composition saves the CMP-08 method, quarterly, at the rate chosen, and drops the LUT")]
    public void Save_Composition()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);
        vm.Gstin = Gstin;
        vm.LutArn = "AD270326012345X";

        vm.IsCompositionScheme = true;
        vm.CompositionRate = vm.CompositionRates[1];

        Assert.False(vm.IsRegularScheme);
        Assert.False(vm.ShowFilingFrequency);
        Assert.False(vm.ShowLut);
        Assert.Equal(new[] { "1% · Traders and manufacturers", "5% · Restaurants", "6% · Services" }, vm.CompositionRates.Select(r => r.Label));

        var saved = Save(vm)!;
        Assert.Equal(IndiaCompany.CompositionMethodId, saved.FilingMethodId);
        Assert.Equal(SalesTaxFrequency.Quarterly, saved.Frequency);
        Assert.Equal("restaurant", saved.SchemeOption);
        Assert.Null(IndiaCompany.LutFor(saved, DateTime.Today));
    }

    [Fact(DisplayName = "QRMP: quarterly reveals the monthly payment choice, and self-assessed is saved")]
    public void Save_Quarterly()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);
        vm.Gstin = Gstin;

        vm.FilesQuarterly = true;
        Assert.False(vm.FilesMonthly);
        Assert.True(vm.ShowMonthlyPayment);
        vm.PaysSelfAssessed = true;
        Assert.False(vm.PaysFixedSum);

        var saved = Save(vm)!;
        Assert.Equal(SalesTaxFrequency.Quarterly, saved.Frequency);
        Assert.True(saved.India!.PaysSelfAssessed);
    }

    [Fact(DisplayName = "CGST Rule 61A: over ₹5 crore of turnover quarterly filing isn't open")]
    public void Quarterly_OverTheLine()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, 6_00_00_000m);
        vm.Gstin = Gstin;

        Assert.False(vm.CanFileQuarterly);
        vm.FilesQuarterly = true;

        Assert.Null(Save(vm));
        Assert.NotNull(vm.Error);
        Assert.Equal("Your turnover is over ₹5 crore, so invoices to businesses need e-invoices, and HSN codes need 6 digits.", vm.TurnoverNote);
    }

    [Fact(DisplayName = "Editing keeps the registration's id, its earlier years' LUTs and a manufacturer's own composition option")]
    public void Edit_KeepsWhatItDoesntShow()
    {
        var registration = new TaxRegistration
        {
            Id = "REG-1", Country = "IN", AgencyId = "in-gst", IsHome = true, Number = Gstin, YearStartMonth = 4,
            FilingMethodId = "composition", SchemeOption = "manufacturer", Frequency = SalesTaxFrequency.Quarterly,
            India = new GstRegistrationDetails { LegalName = "Anil Deshmukh", Luts = [new GstLut { Year = 2019, Arn = "AD271019000001A" }] }
        };
        var vm = new GstRegistrationModalViewModel();

        vm.OpenEdit(registration, Pan, "Deshmukh Home Furnishings", Turnover);

        Assert.True(vm.IsCompositionScheme);
        Assert.Equal("manufacturer", vm.CompositionRate!.Value);
        Assert.Equal("Anil Deshmukh", vm.LegalName);

        var saved = Save(vm)!;
        Assert.Equal("REG-1", saved.Id);
        Assert.Equal("manufacturer", saved.SchemeOption);
        Assert.Equal(2019, Assert.Single(saved.India!.Luts!).Year);
        Assert.Equal(2019, Assert.Single(registration.India.Luts!).Year);
    }

    [Fact(DisplayName = "The GSTIN is required in the GST registration window")]
    public void Save_NeedsGstin()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);

        Assert.Null(Save(vm));
        Assert.Equal("Enter your GSTIN.", vm.Error);
    }

    private static TaxRegistration OnComposition() => new()
    {
        Id = "REG-1", Country = "IN", AgencyId = "in-gst", IsHome = true, Number = Gstin, YearStartMonth = 4,
        FilingMethodId = "composition", SchemeOption = "trader", Frequency = SalesTaxFrequency.Quarterly,
        India = new GstRegistrationDetails { RegisteredFrom = new DateTime(2019, 7, 1) }
    };

    [Fact(DisplayName = "Leaving composition: regular with the last day on composition keeps the composition rate for the returns before it")]
    public void Save_LeavingComposition()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenEdit(OnComposition(), Pan, null, Turnover);

        vm.IsRegularScheme = true;
        Assert.True(vm.ShowCompositionUntil);
        vm.CompositionUntil = new DateTimeOffset(new DateTime(2026, 8, 31), TimeSpan.Zero);
        vm.FilesMonthly = true;
        Assert.True(vm.ShowCompositionRate);

        var saved = Save(vm)!;
        Assert.Equal("regular", saved.FilingMethodId);
        Assert.Equal(SalesTaxFrequency.Monthly, saved.Frequency);
        Assert.Equal("trader", saved.SchemeOption);
        Assert.Equal((null, new DateTime(2026, 8, 31)), (saved.India!.CompositionFrom, saved.India.CompositionUntil));
        Assert.False(GstSchemes.CompositionOn(saved, new DateTime(2026, 9, 1)));
        Assert.True(GstSchemes.CompositionOn(saved, new DateTime(2026, 8, 31)));
    }

    [Fact(DisplayName = "Joining composition: the first day on it shows how often the regular returns before it were filed, and saves it")]
    public void Save_JoiningComposition()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenAdd(Pan, null, Turnover);
        vm.Gstin = Gstin;

        vm.IsCompositionScheme = true;
        Assert.False(vm.ShowFilingFrequency);
        Assert.False(vm.ShowCompositionUntil);
        vm.CompositionFrom = new DateTimeOffset(new DateTime(2026, 4, 1), TimeSpan.Zero);
        Assert.True(vm.ShowFilingFrequency);

        var saved = Save(vm)!;
        Assert.Equal(IndiaCompany.CompositionMethodId, saved.FilingMethodId);
        Assert.Equal(SalesTaxFrequency.Monthly, saved.Frequency);
        Assert.Equal((new DateTime(2026, 4, 1), (DateTime?)null), (saved.India!.CompositionFrom, saved.India.CompositionUntil));
    }

    [Fact(DisplayName = "Composition dates that can't be right block the save with their messages")]
    public void Save_CompositionDatesChecked()
    {
        var vm = new GstRegistrationModalViewModel();
        vm.OpenEdit(OnComposition(), Pan, null, Turnover);
        vm.IsRegularScheme = true;

        vm.CompositionFrom = new DateTimeOffset(new DateTime(2026, 4, 1), TimeSpan.Zero);
        Assert.Null(Save(vm));
        Assert.Equal("Enter the last day on composition, or leave both dates empty.", vm.Error);

        vm.CompositionUntil = new DateTimeOffset(new DateTime(2026, 3, 31), TimeSpan.Zero);
        Assert.Null(Save(vm));
        Assert.Equal("The last day on composition can't be before the first.", vm.Error);

        vm.CompositionFrom = null;
        vm.CompositionUntil = new DateTimeOffset(DateTime.Today.AddDays(10));
        Assert.Null(Save(vm));
        Assert.Equal("The last day on composition can't be after today. Keep Composition chosen until then.", vm.Error);

        vm.IsCompositionScheme = true;
        vm.CompositionFrom = new DateTimeOffset(DateTime.Today.AddDays(10));
        Assert.Null(Save(vm));
        Assert.Equal("Composition can't start after today. Choose it on the day it starts.", vm.Error);
    }
}

/// <summary>Edit Company's India section with the sample company's figures.</summary>
public class IndiaCompanyFieldsViewModelTests
{
    private static CompanyIndia Deshmukh => new()
    {
        Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = 2_40_00_000m, UpiId = "deshmukhhome@hdfcbank"
    };

    [Fact(DisplayName = "The section shows the sample company's PAN holder, turnover with lakh commas, and no e-invoice warning")]
    public void Load_Sample()
    {
        var vm = new IndiaCompanyFieldsViewModel();

        vm.Load(Deshmukh);

        Assert.Equal("Individual", vm.PanHolder);
        Assert.Equal("2,40,00,000", vm.TurnoverText);
        Assert.True(vm.SellsGoods);
        Assert.False(vm.IsProfession);
        Assert.False(vm.IsOverEInvoiceLine);
        Assert.False(vm.HasChanges);
        Assert.True(vm.Validate());
        Assert.Equal(Deshmukh, vm.ToSave());
    }

    [Fact(DisplayName = "Over ₹5 crore the e-invoice warning shows")]
    public void EInvoiceWarning()
    {
        var vm = new IndiaCompanyFieldsViewModel();
        vm.Load(Deshmukh);

        vm.TurnoverText = "₹6,00,00,000";

        Assert.True(vm.IsOverEInvoiceLine);
        Assert.Equal(6_00_00_000m, vm.ToSave()!.TurnoverLastYear);
        Assert.True(vm.HasChanges);
    }

    [Fact(DisplayName = "PAN, TAN and UPI ID that don't fit their patterns block the save with their messages")]
    public void Errors()
    {
        var vm = new IndiaCompanyFieldsViewModel();
        vm.Load(null);

        vm.Pan = "AKXPD482";
        Assert.Null(vm.PanError);
        vm.Tan = "PNED1234FF";
        vm.UpiId = "deshmukhhome";
        vm.TurnoverText = "lots";

        Assert.False(vm.Validate());
        Assert.Equal(IndianIds.PanMessage, vm.PanError);
        Assert.Equal(IndianIds.TanMessage, vm.TanError);
        Assert.Equal(IndianIds.UpiIdMessage, vm.UpiIdError);
        Assert.Equal("Enter an amount, or leave it empty.", vm.TurnoverError);
    }

    [Fact(DisplayName = "The two kinds of business are one choice, and a profession is saved")]
    public void Profession()
    {
        var vm = new IndiaCompanyFieldsViewModel();
        vm.Load(Deshmukh);

        vm.IsProfession = true;

        Assert.False(vm.SellsGoods);
        Assert.True(vm.ToSave()!.IsProfession);
    }

    [Fact(DisplayName = "A company that hasn't typed its turnover starts with its books' figure for last year, which isn't a change")]
    public void Load_BooksTurnover()
    {
        var vm = new IndiaCompanyFieldsViewModel();

        vm.Load(null, 1_85_40_250m);

        Assert.Equal("1,85,40,250", vm.TurnoverText);
        Assert.False(vm.HasChanges);
        Assert.StartsWith("From your books for ", vm.TurnoverHelp);
    }

    [Fact(DisplayName = "An empty PAN is filled from the company's GSTIN; a typed one is kept")]
    public void FillPan()
    {
        var vm = new IndiaCompanyFieldsViewModel();
        vm.Load(null);

        vm.FillPanFrom("AKXPD4821M");
        Assert.Equal("AKXPD4821M", vm.Pan);

        vm.FillPanFrom("AAJFC8821P");
        Assert.Equal("AKXPD4821M", vm.Pan);
        Assert.Null(new IndiaCompanyFieldsViewModel().ToSave());
    }

    [Fact(DisplayName = "Saving Edit Company keeps the person responsible for TDS set in the TDS window")]
    public void KeepsTdsResponsible()
    {
        var person = new TdsResponsibleDetails { Name = "Anil Deshmukh", Designation = "Proprietor", Pan = "AKXPD4821M" };
        var vm = new IndiaCompanyFieldsViewModel();
        vm.Load(Deshmukh with { TdsResponsible = person });

        Assert.False(vm.HasChanges);
        vm.UpiId = "deshmukh@hdfcbank";

        Assert.Equal(person, vm.ToSave()!.TdsResponsible);
    }
}

using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The supplier window's GST and TDS sections, on the sample company Deshmukh Home Furnishings: a sole proprietor
/// with ₹2,40,00,000 of turnover last year, so it deducts TDS from its suppliers.
/// </summary>
public class IndiaSupplierFieldsViewModelTests
{
    private static CompanyInfo Deshmukh(decimal turnover = 2_40_00_000m) => new()
    {
        Country = "India",
        ProvinceState = "MH",
        BusinessType = CompanyInfo.SoleProprietorship,
        India = new CompanyIndia { Pan = "AKXPD4821M", TurnoverLastYear = turnover }
    };

    private static IndiaSupplierFieldsViewModel Opened(Supplier? supplier = null, decimal turnover = 2_40_00_000m)
    {
        var vm = new IndiaSupplierFieldsViewModel();
        vm.Load(supplier, Deshmukh(turnover));
        return vm;
    }

    private static IndiaChoice<T> Choice<T>(IEnumerable<IndiaChoice<T>> choices, T value) => choices.Single(c => Equals(c.Value, value));

    [Fact(DisplayName = "Shree Ganesh Interiors: an individual's PAN, contract work at 1%")]
    public void ShreeGanesh_ContractWork()
    {
        var vm = Opened();

        vm.Pan = "AWZPS7711K";
        vm.DeductTds = true;

        Assert.True(vm.ShowTdsChoice);
        Assert.True(vm.ShowTdsDetails);
        Assert.Equal("Individual", vm.PanHolder);
        Assert.Equal(TdsPayment.ContractWork, vm.SelectedPayment?.Value);
        Assert.Equal("1% (individual). 2% for firms and companies.", vm.RateText);
        Assert.False(vm.ShowNoPanWarning);
        Assert.True(vm.Validate());

        var saved = vm.ToSave()!;
        Assert.Equal(GstStatus.Unregistered, saved.GstStatus);
        Assert.Equal("AWZPS7711K", saved.Pan);
        Assert.True(saved.DeductTds);
        Assert.Equal(TdsPayment.ContractWork, saved.TdsPayment);
        Assert.Null(saved.Gstin);
    }

    [Fact(DisplayName = "Joshi & Associates: a firm's professional fees take 10%")]
    public void Joshi_ProfessionalFees()
    {
        var vm = Opened();

        vm.Pan = "AAFFJ6610B";
        vm.DeductTds = true;
        vm.SelectedPayment = Choice(vm.Payments, TdsPayment.ProfessionalFees);

        Assert.Equal("Firm or LLP", vm.PanHolder);
        Assert.Equal("10%", vm.RateText);

        vm.SelectedPayment = Choice(vm.Payments, TdsPayment.ContractWork);
        Assert.Equal("2% (firm or company). 1% for individuals.", vm.RateText);
    }

    [Fact(DisplayName = "A sole proprietor with ₹80 lakh of turnover last year doesn't deduct TDS: the section stays hidden and a supplier's saved choice is kept for a year it does")]
    public void BelowTurnoverLine_KeepsTheSavedChoice()
    {
        var india = new SupplierIndia { Pan = "AWZPS7711K", DeductTds = true, TdsPayment = TdsPayment.ContractWork };
        var vm = Opened(new Supplier { Name = "Shree Ganesh Interiors", India = india }, turnover: 80_00_000m);

        Assert.False(vm.ShowTdsChoice);
        Assert.False(vm.ShowTdsDetails);
        Assert.False(vm.ShowNoPanWarning);
        Assert.False(vm.HasChanges);
        Assert.Equal(india, vm.ToSave());

        var added = Opened(turnover: 80_00_000m);
        added.Pan = "AWZPS7711K";
        Assert.False(added.ToSave()!.DeductTds);
    }

    [Fact(DisplayName = "Suresh Bhosale: an unregistered landlord whose shop rent carries GST under reverse charge, with no TDS")]
    public void Landlord_ReverseCharge()
    {
        var vm = Opened();

        vm.Pan = "ALQPB3306H";
        vm.ReverseCharge = true;

        Assert.Equal(ReverseChargeSupply.ShopRent, vm.SelectedReverseCharge?.Value);
        Assert.False(vm.ShowGstin);
        Assert.True(vm.Validate());

        var saved = vm.ToSave()!;
        Assert.Equal(GstStatus.Unregistered, saved.GstStatus);
        Assert.Equal(ReverseChargeSupply.ShopRent, saved.ReverseCharge);
        Assert.False(saved.DeductTds);
        Assert.Null(saved.TdsPayment);
    }

    [Fact(DisplayName = "A registered supplier's GSTIN fills an empty PAN box and shows its state")]
    public void Gstin_FillsPan()
    {
        var vm = Opened();

        vm.SelectedStatus = Choice(vm.Statuses, GstStatus.Registered);
        vm.Gstin = "27AAFFJ6610B1ZS";

        Assert.True(vm.ShowGstin);
        Assert.Equal("AAFFJ6610B", vm.Pan);
        Assert.Equal("Maharashtra (27) · check digit OK", vm.GstinCheck);
        Assert.Null(vm.GstinError);
        Assert.Equal("27AAFFJ6610B1ZS", vm.ToSave()!.Gstin);
    }

    [Fact(DisplayName = "A GSTIN never replaces a PAN already typed")]
    public void Gstin_KeepsTypedPan()
    {
        var vm = Opened();

        vm.Pan = "AWZPS7711K";
        vm.SelectedStatus = Choice(vm.Statuses, GstStatus.Registered);
        vm.Gstin = "27AAFFJ6610B1ZS";

        Assert.Equal("AWZPS7711K", vm.Pan);
    }

    [Fact(DisplayName = "A registered supplier needs a valid GSTIN before it saves")]
    public void Registered_NeedsGstin()
    {
        var vm = Opened();
        vm.SelectedStatus = Choice(vm.Statuses, GstStatus.Registered);

        Assert.False(vm.Validate());
        Assert.Equal(IndiaFieldText.MissingGstinMessage, vm.GstinError);

        vm.Gstin = "27AAFFJ6610B1ZA";
        Assert.False(vm.Validate());
        Assert.NotNull(vm.GstinError);

        vm.Gstin = "27AAFFJ6610B1ZS";
        Assert.True(vm.Validate());
    }

    [Fact(DisplayName = "A PAN that isn't 5 letters, 4 digits and a letter stops the save")]
    public void BadPan_Blocks()
    {
        var vm = Opened();

        vm.Pan = "AWZPS771";
        Assert.Null(vm.PanError);
        Assert.False(vm.Validate());
        Assert.Equal("A PAN is 5 letters, 4 digits and a letter, like AKXPD4821M.", vm.PanError);
    }

    [Fact(DisplayName = "Deducting TDS from a supplier with no PAN warns that TDS is 20%")]
    public void NoPan_Warns()
    {
        var vm = Opened();

        vm.DeductTds = true;
        Assert.True(vm.ShowNoPanWarning);
        Assert.Equal("1% for individuals and HUFs, 2% for firms and companies.", vm.RateText);

        vm.Pan = "AWZPS7711K";
        Assert.False(vm.ShowNoPanWarning);
    }

    [Fact(DisplayName = "A lower rate certificate valid to a day before it starts stops the save")]
    public void LowerRate_DatesInOrder()
    {
        var vm = Opened();
        vm.Pan = "AWZPS7711K";
        vm.DeductTds = true;
        vm.HasLowerRate = true;
        vm.CertificateNumber = "LDC2627AWZPS7711K";
        vm.CertificateRateText = "0.5";
        vm.ValidFrom = new DateTimeOffset(new DateTime(2026, 10, 1));
        vm.ValidTo = new DateTimeOffset(new DateTime(2026, 9, 30));

        Assert.False(vm.Validate());
        Assert.Equal(IndiaSupplierFieldsViewModel.CertificateDatesMessage, vm.ValidToError);

        vm.ValidTo = new DateTimeOffset(new DateTime(2027, 3, 31));
        vm.UpToText = "5,00,000";
        Assert.True(vm.Validate());

        var certificate = vm.ToSave()!.LowerRate!;
        Assert.Equal(0.5m, certificate.Rate);
        Assert.Equal(new DateTime(2027, 3, 31), certificate.ValidTo);
        Assert.Equal(5_00_000m, certificate.UpTo);
    }

    [Fact(DisplayName = "A lower rate certificate needs its number and a rate from 0 to 100")]
    public void LowerRate_NumberAndRate()
    {
        var vm = Opened();
        vm.Pan = "AWZPS7711K";
        vm.DeductTds = true;
        vm.HasLowerRate = true;
        vm.CertificateRateText = "120";

        Assert.False(vm.Validate());
        Assert.Equal(IndiaSupplierFieldsViewModel.CertificateNumberMessage, vm.CertificateNumberError);
        Assert.Equal(IndiaSupplierFieldsViewModel.CertificateRateMessage, vm.CertificateRateError);
    }

    [Fact(DisplayName = "A saved supplier opens with its details and no changes")]
    public void Load_RoundTrips()
    {
        var india = new SupplierIndia
        {
            GstStatus = GstStatus.Registered,
            Gstin = "27AAFFJ6610B1ZS",
            Pan = "AAFFJ6610B",
            DeductTds = true,
            TdsPayment = TdsPayment.ProfessionalFees,
            LowerRate = new LowerTdsCertificate { Number = "LDC1", Rate = 2m, ValidFrom = new DateTime(2026, 4, 1), ValidTo = new DateTime(2027, 3, 31), UpTo = 10_00_000m }
        };

        var vm = Opened(new Supplier { Name = "Joshi & Associates", India = india });

        Assert.False(vm.HasChanges);
        Assert.Equal(india, vm.ToSave());
        Assert.Equal("10%", vm.RateText);
        Assert.True(vm.HasLowerRate);

        vm.DeductTds = false;
        Assert.True(vm.HasChanges);
    }

    [Fact(DisplayName = "A supplier left unregistered with no PAN and no TDS saves no India details")]
    public void Untouched_SavesNothing()
    {
        var vm = Opened();

        Assert.Null(vm.ToSave());
        Assert.False(vm.HasChanges);
    }
}

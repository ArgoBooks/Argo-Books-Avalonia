using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The flat tax window: marking a month paid, changing the day or taking it back with undo, other years, and the VAT payer's end of the flat tax.</summary>
public class CzechFlatTaxModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime November15 = new(2027, 11, 15);

    private void SetUp(params (int Year, int Band)[] years)
    {
        Company.Settings.Company.Country = "Czechia";
        Company.Settings.Localization.Currency = "CZK";
        Company.Settings.Company.Czech = new CompanyCzech
        {
            FlatTax = new CzechFlatTaxSetup { Years = [.. years.Select(y => new CzechFlatTaxYearSetup { Year = y.Year, Band = y.Band })] }
        };
    }

    private void MakeVatPayer() =>
        Company.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-cz", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true });

    private CzechFlatTaxModalViewModel Open(DateTime today, int? year = null)
    {
        var window = new CzechFlatTaxModalViewModel(() => today);
        window.Open(year);
        return window;
    }

    private CzechFlatTaxSetup Setup => Company.Settings.Company.Czech!.FlatTax!;

    [Fact]
    public void MarkAsPaid_RecordsTodayAndTakesTheMoneyOut_AndUndoTakesBothBack()
    {
        SetUp((2027, 1));
        Setup.Payments.AddRange(Enumerable.Range(1, 10).Select(month => new CzechFlatTaxPayment { Year = 2027, Month = month, PaidOn = CzechFlatTax.Due(2027, month), Amount = 9_661 }));
        var window = Open(November15);
        Assert.False(window.Months[0].IsNext);
        var november = window.Months[10];
        Assert.True(november.IsNext);

        november.MarkPaidCommand.Execute(null);

        var payment = Assert.Single(Setup.Payments, p => p.Month == 11);
        var entry = Assert.Single(Company.OwnerMoney);
        Assert.Equal((2027, 11, November15, 9_661m), (payment.Year, payment.Month, payment.PaidOn, payment.Amount));
        Assert.Equal((OwnerMoneyDirection.Out, 9_661m, "CZK", November15, payment.OwnerMoneyId), (entry.Direction, entry.Amount, entry.Currency, entry.Date, (string?)entry.Id));
        Assert.True(window.Months[10].IsPaid);
        Assert.True(window.Months[11].IsNext);

        Undo();
        Assert.DoesNotContain(Setup.Payments, p => p.Month == 11);
        Assert.Empty(Company.OwnerMoney);
        Assert.True(window.Months[10].IsNext);

        Redo();
        Assert.Single(Setup.Payments, p => p.Month == 11);
        Assert.Single(Company.OwnerMoney);
    }

    [Fact]
    public void ChangingTheDay_MovesThePaymentAndItsOwnerMoney_AndUndoMovesThemBack()
    {
        SetUp((2027, 1));
        var window = Open(November15);
        window.Months[10].MarkPaidCommand.Execute(null);
        var row = window.Months[10];

        row.EditCommand.Execute(null);
        Assert.True(row.IsEditing);
        row.PaidDate = new DateTimeOffset(new DateTime(2027, 11, 12));

        Assert.Equal(new DateTime(2027, 11, 12), Setup.Payments[0].PaidOn);
        Assert.Equal(new DateTime(2027, 11, 12), Company.OwnerMoney[0].Date);

        Undo();
        Assert.Equal(November15, Setup.Payments[0].PaidOn);
        Assert.Equal(November15, Company.OwnerMoney[0].Date);
    }

    [Fact]
    public void MarkAsNotPaid_TakesThePaymentBack_AndUndoRestoresIt()
    {
        SetUp((2027, 1));
        var window = Open(November15);
        window.Months[10].MarkPaidCommand.Execute(null);

        window.Months[10].MarkNotPaidCommand.Execute(null);

        Assert.Empty(Setup.Payments);
        Assert.Empty(Company.OwnerMoney);
        Assert.False(window.Months[10].IsPaid);

        Undo();
        Assert.Single(Setup.Payments);
        Assert.Single(Company.OwnerMoney);
        Assert.True(window.Months[10].IsPaid);
    }

    [Fact]
    public void AnEarlierYear_ShowsItsOwnAmounts()
    {
        SetUp((2026, 1));

        var window = Open(new DateTime(2027, 1, 5), 2026);

        Assert.Equal([2025, 2026, 2027], window.Years.Select(y => y.Year));
        Assert.Equal((2026, true, true), (window.SelectedYear!.Year, window.HasYear, window.HasAmounts));
        Assert.Equal(new DateTime(2026, 12, 21), window.Months[11].Month.Due);
        Assert.Equal(9_162m, window.Months[11].Month.Amount);
        Assert.False(window.ShowEetOff);

        window.SelectedYear = window.Years.Single(y => y.Year == 2027);
        Assert.Equal(9_661m, window.Months[0].Month.Amount);
        Assert.True(window.ShowEetOff);
    }

    [Fact]
    public void AYearWithoutOfficialAmounts_SaysSo()
    {
        SetUp((2027, 2));

        var window = Open(new DateTime(2028, 3, 1));

        Assert.Equal(2028, window.SelectedYear!.Year);
        Assert.True(window.HasYear);
        Assert.False(window.HasAmounts);
        Assert.Contains("2028", window.NoAmountsText);
        Assert.Equal(new DateTime(2028, 2, 21), window.Months[1].Month.Due);
    }

    [Fact]
    public void PickingABand_ForAYearCarriedOn_SavesThatYear()
    {
        SetUp((2026, 1));
        var window = Open(new DateTime(2027, 1, 5));
        Assert.Equal(1, window.SelectedBand!.Number);

        window.SelectedBand = window.Bands.Single(b => b.Number == 3);

        Assert.Equal(3, Setup.Years.Single(y => y.Year == 2027).Band);
        Assert.Equal(27_139m, window.Months[0].Month.Amount);

        window.SelectedBand = window.Bands.Single(b => b.Number == 0);
        Assert.False(window.HasYear);
        Assert.Empty(window.Months);
    }

    [Fact]
    public void AVatPayerOutsideTheFlatTax_SeesOnlyThatItIsClosed()
    {
        Company.Settings.Company.Country = "Czechia";
        MakeVatPayer();

        var window = Open(November15);

        Assert.True(window.IsClosed);
        Assert.False(window.ShowYearPicker);
        Assert.False(window.HasYear);
    }

    [Fact]
    public void BecomingAVatPayer_KeepsTheYearWithAWarning_AndClosesTheNext()
    {
        SetUp((2027, 1));
        MakeVatPayer();

        var window = Open(November15);

        Assert.True(window.EndsWithVat);
        Assert.True(window.HasYear);
        Assert.False(window.ShowNotice);
        Assert.Contains("15 days", window.VatEndText);

        window.VatPayerDate = new DateTimeOffset(new DateTime(2027, 10, 1));

        Assert.Equal(new DateTime(2027, 10, 1), Setup.VatPayerFrom);
        // Fifteen days on is Saturday 16 October, so the notice is due on Monday the 18th.
        Assert.Contains(new DateTime(2027, 10, 18).ToString(DateFormats.Short), window.VatEndText);

        var nextYear = Open(new DateTime(2028, 1, 15));
        Assert.True(nextYear.IsClosed);
        Assert.True(nextYear.ShowYearPicker);
    }
}

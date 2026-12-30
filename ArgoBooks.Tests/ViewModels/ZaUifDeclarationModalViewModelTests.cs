using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Fynbos Bakery's UIF declaration for December 2026, on 4 January 2027, with nine files sent before it.</summary>
[Collection("ModalViewModels")]
public class ZaUifDeclarationModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = new(2027, 1, 4);
    private static readonly DateTime December = new(2026, 12, 1);

    private readonly CompanyData _bakery = NineFilesSent();

    private static CompanyData NineFilesSent()
    {
        CompanyData data = ZaSampleYear.Build(Today);
        data.ZaPayrollFilings!.NextUifFile = 10;
        return data;
    }

    private ZaUifDeclarationModalViewModel Open()
    {
        var window = new ZaUifDeclarationModalViewModel(() => _bakery, () => Today);
        window.Open(December);
        return window;
    }

    [Fact]
    public void December_ShowsSixPeopleAndTheTotals()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.Equal("UIF declaration for December 2026", window.Title);
        Assert.Equal(
            [("Naledi Mokoena", "8206140231080", "79,325.00", "17,712.00", "354.24", "Employed"),
             ("Pieter van der Merwe", "6003145107080", "29,523.75", "17,712.00", "354.24", "Employed"),
             ("Ayesha Patel", "9509020449089", "44,500.00", "17,712.00", "354.24", "Employed"),
             ("Sipho Dlamini", "0204205822081", "5,400.00", "5,400.00", "108.00", "Employed"),
             ("Thabo Nkosi", "9911055390081", "7,532.31", "7,532.31", "150.64", "Employed"),
             ("Lerato Khumalo", "0501220688086", "6,720.00", "6,720.00", "134.40", "Employed")],
            window.Rows.Select(r => (r.Name, r.IdNumber, r.TaxablePay, r.PayForUif, r.Uif, r.Status)));
        Assert.Equal("173,001.06", window.TotalTaxablePay);
        Assert.Equal("72,788.31", window.TotalPayForUif);
        Assert.Equal("1,455.76", window.TotalUif);
        Assert.Empty(window.NoIdLines);
    }

    [Fact]
    public void TheFileIsNamedForTheLabourReferenceAndTheNextNumber()
    {
        var window = Open();

        Assert.Equal("02648757.010", window.FileName);
        Assert.Equal("File name 02648757.010. Email it to declarations@labour.gov.za with the subject \"Declaration\", or upload the same figures on uFiling.",
            window.HowToSend);
        Assert.False(window.IsSent);
    }

    [Fact]
    public void MarkAsSent_StoresTheFileAndMovesTheNumberOn()
    {
        var window = Open();
        int sent = 0;
        window.Sent += (_, _) => sent++;

        window.MarkSentCommand.Execute(null);

        Assert.Equal(11, _bakery.ZaPayrollFilings!.NextUifFile);
        var filed = Assert.Single(_bakery.ZaPayrollFilings.Returns, r => r.Kind == ZaReturnKinds.Uif);
        Assert.Equal(("2026-12", "02648757.010", Today), (filed.Key, filed.Reference, filed.FiledOn));
        Assert.True(window.IsSent);
        Assert.Equal("Sent 02648757.010", window.SentText);
        Assert.Equal(1, sent);

        var filings = new ZaPayrollFilingsModalViewModel(() => _bakery, () => Today, ZaSampleYear.EditionFor);
        filings.Open();
        Assert.Equal("Sent 02648757.010", filings.Months[0].UifText);
    }

    [Fact]
    public void UndoingMarkAsSent_PutsTheNumberBack()
    {
        var window = Open();
        window.MarkSentCommand.Execute(null);

        Undo();

        Assert.Equal(10, _bakery.ZaPayrollFilings!.NextUifFile);
        Assert.DoesNotContain(_bakery.ZaPayrollFilings.Returns, r => r.Kind == ZaReturnKinds.Uif);
        Assert.False(window.IsSent);
        Assert.Equal("02648757.010", window.FileName);
    }

    [Fact]
    public void ASentMonth_OffersToReplaceTheFileOrSendACorrection()
    {
        var window = Open();
        window.MarkSentCommand.Execute(null);

        Assert.True(window.IsReplace);
        Assert.Equal("02648757.010", window.FileName);

        window.IsCorrection = true;
        Assert.Equal("02648757.011", window.FileName);

        window.MarkSentCommand.Execute(null);
        Assert.Equal(12, _bakery.ZaPayrollFilings!.NextUifFile);
        Assert.Equal("Sent 02648757.011", window.SentText);
    }

    [Fact]
    public void ATestFile_CannotBeMarkedSent()
    {
        var window = Open();

        window.Test = true;

        Assert.False(window.MarkSentCommand.CanExecute(null));
    }
}

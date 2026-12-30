using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Fynbos Bakery's interim EMP501 for 2026/27 on 20 October 2026, the day it is submitted.</summary>
[Collection("ModalViewModels")]
public class ZaEmp501ModalViewModelTests : ModalViewModelTestBase
{
    private static readonly DateTime Today = ZaSampleYear.InterimSubmitted;

    private readonly CompanyData _bakery = ZaSampleYear.Build(Today.AddDays(-1));

    private ZaEmp501ModalViewModel Open(string period = "08")
    {
        var window = new ZaEmp501ModalViewModel(() => _bakery, () => Today, ZaSampleYear.EditionFor);
        window.Open(2027, period);
        return window;
    }

    [Fact]
    public void Interim_ShowsEachMonthAndTheTotals()
    {
        var window = Open();

        Assert.True(window.IsOpen);
        Assert.Equal("EMP501 interim 2026/27 (March to August 2026)", window.Title);
        Assert.Equal(
            [("Mar 2026", "21,722.87", "1,302.49", "1,314.72", "1,725.00", "22,615.08"),
             ("Apr 2026", "21,721.19", "1,302.43", "1,314.72", "1,725.00", "22,613.34"),
             ("May 2026", "21,719.51", "1,302.36", "1,314.72", "1,725.00", "22,611.59"),
             ("Jun 2026", "21,719.13", "1,302.35", "1,314.72", "1,725.00", "22,611.20"),
             ("Jul 2026", "21,717.40", "1,366.28", "1,442.72", "2,550.00", "21,976.40"),
             ("Aug 2026", "21,715.66", "1,353.42", "1,417.12", "3,112.50", "21,373.70")],
            window.Months.Select(m => (m.Month, m.Paye, m.Sdl, m.Uif, m.Eti, m.Paid)));
        Assert.Equal(("Total", "130,315.76", "7,929.33", "8,118.72", "12,562.50", "133,801.31"),
            (window.Total!.Month, window.Total.Paye, window.Total.Sdl, window.Total.Uif, window.Total.Eti, window.Total.Paid));
        Assert.Equal("On certificates: PAYE 130,315.76 · SDL 7,929.33 · UIF 8,118.72.", window.CertificateTotals);
        Assert.True(window.Matches);
        Assert.Empty(window.Differences);
    }

    [Fact]
    public void Interim_ListsSixCertificates()
    {
        var window = Open();

        Assert.Equal(
            [("Naledi Mokoena", "IRP5", "723076789120270800000000000001", ""),
             ("Pieter van der Merwe", "IRP5", "723076789120270800000000000002", ""),
             ("Ayesha Patel", "IRP5", "723076789120270800000000000003", ""),
             ("Sipho Dlamini", "IT3(a)", "723076789120270800000000000004", "Reason 02: below the tax threshold"),
             ("Thabo Nkosi", "IT3(a)", "723076789120270800000000000005", "Reason 02: below the tax threshold"),
             ("Lerato Khumalo", "IT3(a)", "723076789120270800000000000006", "Reason 02: below the tax threshold")],
            window.Certificates.Select(c => (c.Name, c.Kind, c.Number, c.Note)));
        Assert.Empty(window.Missing);
    }

    [Fact]
    public void Interim_DoesNotOfferPrint()
    {
        Assert.False(Open().CanPrint);
        Assert.True(Open("02").CanPrint);
    }

    [Fact]
    public void MarkAsSubmitted_IssuesTheSixCertificates()
    {
        var window = Open();
        int submitted = 0;
        window.Submitted += (_, _) => submitted++;

        window.MarkSubmittedCommand.Execute(null);

        ZaPayrollFilingRecords records = _bakery.ZaPayrollFilings!;
        Assert.Equal(Enumerable.Range(1, 6).Select(n => $"7230767891202708{n:D14}"), records.Certificates.Select(c => c.Number));
        Assert.All(records.Certificates, c => Assert.Equal(Today, c.IssuedOn));
        Assert.Equal(7, records.NextCertificate);
        var filed = Assert.Single(records.Returns, r => r.Kind == ZaReturnKinds.Emp501Interim);
        Assert.Equal(("2027", Today), (filed.Key, filed.FiledOn));
        Assert.True(window.IsSubmitted);
        Assert.False(window.MarkSubmittedCommand.CanExecute(null));
        Assert.Equal("Submitted 2026-10-20 · 6 certificates", window.SubmittedText);
        Assert.Equal(1, submitted);
    }

    [Fact]
    public void UndoingMarkAsSubmitted_TakesTheCertificatesBack()
    {
        var window = Open();
        window.MarkSubmittedCommand.Execute(null);

        Undo();

        Assert.Empty(_bakery.ZaPayrollFilings!.Certificates);
        Assert.Equal(1, _bakery.ZaPayrollFilings.NextCertificate);
        Assert.False(window.IsSubmitted);
        Assert.True(window.MarkSubmittedCommand.CanExecute(null));
    }
}

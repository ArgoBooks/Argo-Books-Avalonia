using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>The month's Domínio file: the company, its customers and each NFS-e with its ISS, in the pipe separated layout.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class DominioExportTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static readonly DominioCodes Codes = new() { Accumulator = "10", AccumulatorWithheld = "11", Entries = false };

    private static Invoice Issued(CompanyData data, string number, string customerId, DateTime issued, decimal amount, bool fair = false)
    {
        var invoice = Invoice(data, number, customerId, issued, amount, fair);
        invoice.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Brazil, Status = EInvoiceStatus.Accepted };
        invoice.EInvoice.Ids.NfseNumber = number;
        return invoice;
    }

    private static string[][] Records(DominioFile file, string kind) =>
        [.. file.Text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')).Where(f => f[1] == kind)];

    [Fact]
    public void EachNote_CarriesItsAcumuladorCfpsAndIss()
    {
        var data = Company();
        Issued(data, "31", Padaria, new DateTime(2027, 4, 5), 4_800m);
        Issued(data, "32", Agromaquinas, new DateTime(2027, 4, 9), 9_500m, fair: true);

        var file = DominioExport.Build(data, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), Codes);

        Assert.StartsWith("|0000|34812576000175|\r\n", file.Text);
        Assert.EndsWith("|\r\n", file.Text);
        Assert.Equal(2, Records(file, "0010").Length);
        var notes = Records(file, "3000");
        Assert.Equal(("10", "9101", "4800,00"), (notes[0][5], notes[0][21], notes[0][12]));
        Assert.Equal(("11", "9102", "9500,00"), (notes[1][5], notes[1][21], notes[1][12]));
        var iss = Records(file, "3020");
        Assert.Equal("3", iss[0][2]);
        Assert.Equal(("18", "3,02", "286,90"), (iss[1][2], iss[1][5], iss[1][6]));
        Assert.Equal((2, 1, 14_300m), (file.Notes, file.NotesWithheld, file.NotesTotal));
    }

    [Fact]
    public void ACancelledOrReplacedNote_IsListedAtNothing_AndItsSubstituteCarriesTheRevenue()
    {
        var data = Company();
        Issued(data, "31", Padaria, new DateTime(2027, 4, 5), 4_800m).EInvoice!.Ids.NfseCancelledAt = new DateTime(2027, 4, 6);
        Substitute(data, Issued(data, "32", Padaria, new DateTime(2027, 4, 7), 2_600m), "33");

        var file = DominioExport.Build(data, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), Codes);

        var notes = Records(file, "3000");
        Assert.Equal(["31", "32", "33"], notes.Select(n => n[7]));
        Assert.Equal(["2", "2", "11"], notes.Select(n => n[20]));
        Assert.Equal(["0,00", "0,00", "2600,00"], notes.Select(n => n[12]));
        Assert.Equal(["01/04/2027", "09/04/2027"], notes[2][10..12]);
        Assert.Single(Records(file, "3020"));
        Assert.Equal((3, 2_600m), (file.Notes, file.NotesTotal));
    }

    [Fact]
    public void TheFile_IsWindows1252()
    {
        var data = Company();
        Issued(data, "31", Padaria, new DateTime(2027, 4, 5), 4_800m);
        var file = DominioExport.Build(data, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), Codes);

        var bytes = DominioFile.Encoding.GetBytes(file.Text);

        Assert.Contains((byte)0xE3, bytes);
        Assert.Equal(file.Text, DominioFile.Encoding.GetString(bytes));
    }
}

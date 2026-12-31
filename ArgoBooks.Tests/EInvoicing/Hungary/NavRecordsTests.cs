using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NavRecordsTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public NavRecordsTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    private static CompanyData WithInvoices(params (string Number, DateTime Date, bool Draft)[] invoices)
    {
        var data = Company();
        var i = 0;
        foreach (var (number, date, draft) in invoices)
        {
            var invoice = Invoice(data, $"INV-{++i}", number);
            invoice.IssueDate = date;
            invoice.DueDate = date.AddDays(8);
            invoice.Status = draft ? InvoiceStatus.Draft : InvoiceStatus.Sent;
            data.Invoices.Add(invoice);
        }
        return data;
    }

    [Fact]
    public void ByDate_ExportsEveryIssuedInvoiceInTheRangeAsInvoiceData()
    {
        var data = WithInvoices(
            ("DUNA-2027-0001", new DateTime(2027, 3, 1), false),
            ("DUNA-2027-0003", new DateTime(2027, 3, 20), false),
            ("DUNA-2027-0002", new DateTime(2027, 3, 10), false),
            ("DUNA-2027-0004", new DateTime(2027, 3, 12), true));

        var files = NavAuditExport.ByDate(data, new DateOnly(2027, 3, 5), new DateOnly(2027, 3, 31));

        Assert.Equal(new[] { "DUNA-2027-0002", "DUNA-2027-0003" }, files.Select(f => f.Number));
        Assert.Equal("NAV_DUNA-2027-0002.xml", files[0].FileName);
        foreach (var file in files)
        {
            AssertValid(file.Content);
            Assert.Equal(file.Number, XDocument.Load(new MemoryStream(file.Content)).Root!.Element(NavXml.DataNs + "invoiceNumber")!.Value);
        }
    }

    [Fact]
    public void ByDate_UsesTheFileNavReceivedWhenThereIsOne()
    {
        var data = WithInvoices(("DUNA-2027-0001", IssueDay, false));
        var sent = Encoding.UTF8.GetBytes("<InvoiceData>as sent</InvoiceData>");
        data.Invoices[0].EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Hungary, Format = EInvoiceFormat.NavInvoiceData, Status = EInvoiceStatus.Accepted, File = sent };

        var file = Assert.Single(NavAuditExport.ByDate(data, DateOnly.FromDateTime(IssueDay), DateOnly.FromDateTime(IssueDay)));

        Assert.Equal(sent, file.Content);
    }

    [Fact]
    public void ByNumber_StaysInOneSeriesAndOrdersByTheRunningNumber()
    {
        var data = WithInvoices(
            ("DUNA-2027-10", IssueDay, false),
            ("DUNA-2027-1", IssueDay, false),
            ("DUNA-2027-9", IssueDay, false),
            ("DUNA-2027-2", IssueDay, false),
            ("EXP-2027-5", IssueDay, false),
            ("DUNA-2027-11", IssueDay, false));

        var files = NavAuditExport.ByNumber(data, "DUNA-2027-2", "DUNA-2027-10");

        Assert.Equal(new[] { "DUNA-2027-2", "DUNA-2027-9", "DUNA-2027-10" }, files.Select(f => f.Number));
    }

    [Fact]
    public void Zip_HoldsEachFileOnceWithItsOwnName()
    {
        var files = new[]
        {
            new NavAuditFile("A/1", new DateOnly(2027, 3, 1), "NAV_A_1.xml", [1]),
            new NavAuditFile("A 1", new DateOnly(2027, 3, 2), "NAV_A_1.xml", [2]),
            new NavAuditFile("A-2", new DateOnly(2027, 3, 3), "NAV_A-2.xml", [3])
        };

        using var zip = new ZipArchive(new MemoryStream(NavAuditExport.Zip(files)));

        Assert.Equal(new[] { "NAV_A_1.xml", "NAV_A_1_2.xml", "NAV_A-2.xml" }, zip.Entries.Select(e => e.FullName));
        using var second = new MemoryStream();
        zip.Entries[1].Open().CopyTo(second);
        Assert.Equal(new byte[] { 2 }, second.ToArray());
    }

    [Fact]
    public void Numbering_FindsGapsAndRepeats()
    {
        var data = WithInvoices(
            ("DUNA-1", IssueDay, false),
            ("DUNA-2", IssueDay, false),
            ("DUNA-5", IssueDay, false),
            ("DUNA-5", IssueDay.AddDays(1), false),
            ("DUNA-3", IssueDay, true),
            ("EXP-1", IssueDay, false));

        var report = NavNumbering.Check(data);

        Assert.False(report.IsClean);
        Assert.Equal("DUNA-5", Assert.Single(report.Duplicates));
        var gap = Assert.Single(report.Gaps);
        Assert.Equal(("DUNA-2", "DUNA-5", 2L), (gap.After, gap.Before, gap.Missing));
    }

    [Fact]
    public void Numbering_AnUnbrokenSeriesIsClean()
    {
        var data = WithInvoices(("DUNA-1", IssueDay, false), ("DUNA-2", IssueDay, false), ("DUNA-3", IssueDay.AddDays(2), false));

        Assert.True(NavNumbering.Check(data).IsClean);
    }

    [Fact]
    public void Deadlines_FollowNavsTimingRules()
    {
        Assert.Equal(new DateTime(2027, 3, 12).AddDays(1).AddTicks(-1), EInvoiceDeadlines.ToSend(EInvoiceCountry.Hungary, new DateTime(2027, 3, 10, 15, 0, 0), false));
        Assert.True(EInvoiceDeadlines.ToResend(EInvoiceCountry.Hungary, new DateTime(2027, 3, 12, 10, 0, 0), IssueDay) >= new DateTime(2027, 3, 17));
    }

    [Theory]
    [InlineData("INVALID_SECURITY_USER", NavMessages.LoginMeaning)]
    [InlineData("NOT_REGISTERED_CUSTOMER", NavMessages.NotRegisteredMeaning)]
    [InlineData("INVALID_CUSTOMER", NavMessages.WrongCustomerMeaning)]
    [InlineData("INVALID_USER_RELATION", NavMessages.RelationMeaning)]
    [InlineData("FORBIDDEN", NavMessages.ForbiddenMeaning)]
    [InlineData("INVALID_REQUEST_SIGNATURE", NavMessages.SignatureMeaning)]
    [InlineData("INVALID_EXCHANGE_TOKEN", NavMessages.TokenMeaning)]
    [InlineData("MAINTENANCE_MODE", NavMessages.MaintenanceMeaning)]
    [InlineData("OPERATION_FAILED", NavMessages.FailedMeaning)]
    [InlineData("TOO_MANY_REQUESTS", NavMessages.BusyMeaning)]
    [InlineData("INVALID_TIMESTAMP", NavMessages.ClockMeaning)]
    [InlineData("INVOICE_NUMBER_NOT_UNIQUE", NavMessages.NumberUsedMeaning)]
    [InlineData("INVALID_INVOICE_REFERENCE", NavMessages.ReferenceMeaning)]
    [InlineData("INVALID_REQUEST", NavMessages.SoftwareMeaning)]
    [InlineData("BAD_QUERY_PARAM_DATE_RANGE", NavMessages.SoftwareMeaning)]
    [InlineData("INCORRECT_COUNTY_CODE", NavMessages.CodeMeaning)]
    [InlineData("INCORRECT_LINE_CALCULATION_GROSS", NavMessages.LineMeaning)]
    [InlineData("INCORRECT_SUMMARY_CALCULATION_NET", NavMessages.SummaryMeaning)]
    [InlineData("SOMETHING_NAV_ADDS_LATER", NavMessages.DefaultMeaning)]
    public void Messages_SayWhatEachCodeMeans(string code, string meaning)
    {
        var text = NavMessages.For(code);

        Assert.Equal(meaning, text.Meaning);
        Assert.NotEmpty(text.Steps);
    }

    [Fact]
    public void Messages_AnUnknownWarningSaysTheInvoiceWasAccepted()
    {
        var problem = NavMessages.Problem("SOMETHING_NAV_ADDS_LATER", " NAV's words ", warning: true);

        Assert.Equal(("NAV SOMETHING_NAV_ADDS_LATER", NavMessages.WarningMeaning, "NAV's words"), (problem.Code, problem.Meaning, problem.SystemText));
    }

    [Fact]
    public void Texts_UsePlainPunctuation()
    {
        var texts = new[] { typeof(NavMessages), typeof(NavRoute), typeof(HungaryChecks) }
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (f.Name, Value: (string)f.GetRawConstantValue()!)).ToList();

        Assert.NotEmpty(texts);
        Assert.All(texts, t => Assert.False(t.Value.Contains('\u2014') || t.Value.Contains(" - "), t.Name));
    }
}

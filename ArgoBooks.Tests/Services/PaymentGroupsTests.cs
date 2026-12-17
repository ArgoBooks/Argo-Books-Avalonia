using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class PaymentGroupsTests
{
    [Fact] public void Fill_PaysEachInOrderUntilTheMoneyRunsOut() =>
        Assert.Equal([1746.13m, 2253.87m, 0m], PaymentAllocation.Fill(4000m, [1746.13m, 3218.25m, 2665.64m]));
    [Fact] public void Fill_ExactTotal_PaysEveryInvoice() =>
        Assert.Equal([1746.13m, 3218.25m, 2665.64m], PaymentAllocation.Fill(7630.02m, [1746.13m, 3218.25m, 2665.64m]));
    [Fact] public void Fill_MoreThanOwed_LeavesTheRestUnspent() =>
        Assert.Equal([1000m, 2000m], PaymentAllocation.Fill(9000m, [1000m, 2000m]));
    [Fact] public void Fill_Nothing_AppliesNothing() =>
        Assert.Equal([0m, 0m], PaymentAllocation.Fill(0m, [5m, 6m]));

    private static (CompanyData Data, Invoice Invoice) Setup(params Payment[] payments)
    {
        var invoice = new Invoice { Id = "INV-1", Total = 100m, OriginalCurrency = "USD" };
        var data = new CompanyData();
        data.Invoices.Add(invoice);
        data.Payments.AddRange(payments);
        return (data, invoice);
    }

    private static Payment Pay(string id, decimal amount, string currency = "USD", string invoiceId = "INV-1", string? groupId = null) =>
        new() { Id = id, InvoiceId = invoiceId, Amount = amount, OriginalCurrency = currency, GroupId = groupId };

    [Fact]
    public void Owes_TakesOffPaymentsInTheInvoicesCurrency()
    {
        var (data, invoice) = Setup(Pay("PAY-1", 30m), Pay("PAY-2", 50m, "CAD"));
        Assert.Equal(70m, InvoiceTotalsService.Owes(invoice, data.Payments));
    }

    [Fact]
    public void Owes_LeavesOutTheNamedPayments()
    {
        var (data, invoice) = Setup(Pay("PAY-1", 30m), Pay("PAY-2", 50m, "CAD"));
        Assert.Equal(100m, InvoiceTotalsService.Owes(invoice, data.Payments, new HashSet<string> { "PAY-1" }));
    }

    [Fact]
    public void Owes_CountsAWriteOff()
    {
        var writeOff = Pay("PAY-1", -20m);
        writeOff.IsRefund = true;
        writeOff.IsCreditNote = true;
        writeOff.IsBadDebt = true;
        var (data, invoice) = Setup(writeOff);
        Assert.Equal(80m, InvoiceTotalsService.Owes(invoice, data.Payments));
    }

    [Fact]
    public void Parts_FindsEveryPartOfAGroup_EvenWhenItsFirstPartIsGone()
    {
        var (data, _) = Setup(Pay("PAY-2", 10m, groupId: "PAY-1"), Pay("PAY-3", 10m, groupId: "PAY-1"));
        Assert.Equal(["PAY-2", "PAY-3"], PaymentGroups.Parts(data, "PAY-1").Select(p => p.Id));
        Assert.Empty(PaymentGroups.Parts(data, "PAY-2"));
    }

    [Fact]
    public void Parts_FindsAPaymentRecordedAlone()
    {
        var (data, _) = Setup(Pay("PAY-4", 10m));
        Assert.Equal(["PAY-4"], PaymentGroups.Parts(data, "PAY-4").Select(p => p.Id));
    }

    [Fact]
    public void Describe_NamesTheInvoicesAGroupPays()
    {
        var (data, _) = Setup(Pay("PAY-2", 10m, invoiceId: "I-19", groupId: "PAY-1"), Pay("PAY-3", 10m, invoiceId: "I-21", groupId: "PAY-1"));
        data.Invoices.Add(new Invoice { Id = "I-19", InvoiceNumber = "INV-019" });
        data.Invoices.Add(new Invoice { Id = "I-21", InvoiceNumber = "INV-021" });
        Assert.Equal("Payment for INV-019, INV-021", PaymentGroups.Describe(data, data.Payments));
    }

    [Fact]
    public void GroupId_IsSavedAsGroupId_AndMissingMeansNone()
    {
        Assert.Contains("\"groupId\":\"PAY-1\"", JsonSerializer.Serialize(new Payment { Id = "PAY-2", GroupId = "PAY-1" }));
        Assert.Null(JsonSerializer.Deserialize<Payment>("{\"id\":\"PAY-2\"}")!.GroupId);
    }
}

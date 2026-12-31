using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>What the law requires works on every plan, and only the extras need Premium.</summary>
public class EInvoicingAccessTests
{
    [Theory]
    [InlineData(EInvoicingPremiumFeature.IncomingToExpense)]
    [InlineData(EInvoicingPremiumFeature.KsefNumberOnPayments)]
    [InlineData(EInvoicingPremiumFeature.GreekExpenseClassification)]
    [InlineData(EInvoicingPremiumFeature.GermanMailbox)]
    public void PremiumExtra_NeedsAPaidPlanOrATrial(EInvoicingPremiumFeature feature)
    {
        Assert.False(EInvoicingAccess.Allows(PlanTier.Free, false, feature));
        Assert.True(EInvoicingAccess.Allows(PlanTier.Free, true, feature));
        Assert.True(EInvoicingAccess.Allows(PlanTier.Premium, false, feature));
        Assert.True(EInvoicingAccess.Allows(PlanTier.PremiumPayroll, false, feature));
        Assert.True(EInvoicingAccess.Allows(PlanTier.PremiumPayrollCanada, false, feature));
    }

    [Fact]
    public void PlainInvoice_CountsTowardTheFreePlan()
    {
        Assert.True(EInvoicingAccess.CountsTowardFreePlan(new Invoice()));
        Assert.True(EInvoicingAccess.CountsTowardFreePlan(new Invoice { EInvoiceDetails = new InvoiceEInvoiceDetails { TypeCode = "380" } }));
    }

    [Theory]
    [InlineData("381", null)]
    [InlineData("383", null)]
    [InlineData("384", null)]
    [InlineData(null, "INV-001")]
    public void CorrectionOrCreditNote_DoesNotCount(string? typeCode, string? precedingInvoiceId)
    {
        var invoice = new Invoice { EInvoiceDetails = new InvoiceEInvoiceDetails { TypeCode = typeCode, PrecedingInvoiceId = precedingInvoiceId } };

        Assert.False(EInvoicingAccess.CountsTowardFreePlan(invoice));
    }

    [Fact]
    public void Customer_IsAConsumerWhenMarkedSoOrWithoutATaxNumber()
    {
        Assert.True(CustomerKind.IsConsumer(new Customer()));
        Assert.False(CustomerKind.IsConsumer(new Customer { TaxNumber = "PL5260250995" }));
        Assert.True(CustomerKind.IsConsumer(new Customer { TaxNumber = "PL5260250995", EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true } }));
        Assert.False(CustomerKind.IsConsumer(new Customer { EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false } }));
        Assert.True(CustomerKind.IsConsumer(new Customer { EInvoicing = new CustomerEInvoiceDetails() }));
    }
}

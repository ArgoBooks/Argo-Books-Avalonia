using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Payroll on the accrual basis, refunds recorded with returns, and the Balance Sheet's equity
/// (docs/Calculations.md §9 and §10). Every amount is in USD, so nothing needs converting.
/// </summary>
public class PayrollAndReturnBooksTests
{
    private static readonly DateTime PayDate = new(2024, 6, 14);

    private static readonly ReportFilters Year2024 = new()
    {
        StartDate = new DateTime(2024, 1, 1),
        EndDate = new DateTime(2024, 12, 31)
    };

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, Year2024).GetReportData(type);

    private static decimal Amount(AccountingTableData data, string label)
    {
        var formatted = data.Rows.Single(r => r.Label == label).Values[0];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    private static Expense Expense(string id, DateTime date, decimal total, decimal tax = 0m) => new()
    {
        Id = id, Date = date, Description = id, OriginalCurrency = "USD", Total = total, Amount = total - tax, TaxAmount = tax,
        LineItems = [new LineItem { Description = id, Quantity = 1, UnitPrice = total - tax }]
    };

    #region Payroll

    /// <summary>
    /// One approved run: $1,000 gross, $186 withheld, $814 net pay recorded as an expense, and $72.40
    /// of employer CPP and EI, so $258.40 is owed to the agencies.
    /// </summary>
    private static CompanyData PaidRun(string province = "ON")
    {
        var data = new CompanyData();
        var wages = Expense("EXP-W", PayDate, 814m);
        data.Expenses.Add(wages);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = PayDate, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeName = "Pat", Province = province, GrossPay = 1000m, CppEmployee = 50m, CppEmployer = 50m,
                    EiEmployee = 16m, EiEmployer = 22.4m, FederalTax = 80m, ProvincialTax = 40m, NetPay = 814m,
                    ExpenseId = wages.Id
                }
            ]
        });
        return data;
    }

    [Fact]
    public void IncomeStatement_CountsGrossPayAndTheEmployersShare_NotTheNetPayExpense()
    {
        var result = Report(PaidRun(), AccountingReportType.IncomeStatement);

        Assert.Equal(1000m, Amount(result, "Wages and Salaries"));
        Assert.Equal(72.4m, Amount(result, "Employer Payroll Contributions"));
        Assert.Equal(1072.4m, Amount(result, "Total Operating Expenses"));
        Assert.DoesNotContain(result.Rows, r => r.Label == "Uncategorized");
    }

    [Fact]
    public void BalanceSheet_OwesTheRemittanceUntilItsPaymentIsRecorded()
    {
        var data = PaidRun();

        var before = Report(data, AccountingReportType.BalanceSheet);
        Assert.Equal(258.4m, Amount(before, "Payroll Remittances Owing"));
        Assert.Equal(-814m, Amount(before, "Cash (Estimated)"));
        Assert.Equal(Amount(before, "TOTAL ASSETS"), Amount(before, "TOTAL LIABILITIES & EQUITY"));

        PayrollBooks.RecordRemittance(data, new DateTime(2024, 7, 15));

        var after = Report(data, AccountingReportType.BalanceSheet);
        Assert.DoesNotContain(after.Rows, r => r.Label == "Payroll Remittances Owing");
        Assert.Equal(-1072.4m, Amount(after, "Cash (Estimated)"));
        Assert.Equal(Amount(after, "TOTAL ASSETS"), Amount(after, "TOTAL LIABILITIES & EQUITY"));

        // The remittance expense isn't a second payroll cost on the Income Statement.
        Assert.Equal(1072.4m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Operating Expenses"));
    }

    [Fact]
    public void BalanceSheet_StillOwesARemittancePaidAfterItsDate()
    {
        var data = PaidRun();
        PayrollBooks.RecordRemittance(data, new DateTime(2025, 1, 10));

        Assert.Equal(258.4m, Amount(Report(data, AccountingReportType.BalanceSheet), "Payroll Remittances Owing"));
    }

    [Fact]
    public void RecordRemittance_PaysEachAgencyItsShare_AndUndoTakesItBack()
    {
        var data = PaidRun("QC");
        var run = data.PayRuns[0];

        var recorded = PayrollBooks.RecordRemittance(data, new DateTime(2024, 7, 15));

        // Quebec income tax and QPP go to Revenu Quebec; federal tax and EI go to CRA.
        Assert.Equal(2, recorded.Count);
        Assert.Equal(118.4m, recorded.Single(r => r.Agency == PayrollBooks.Agency.Cra).Expense.Total);
        Assert.Equal(140m, recorded.Single(r => r.Agency == PayrollBooks.Agency.Quebec).Expense.Total);
        Assert.NotNull(run.CraRemittanceExpenseId);
        Assert.Empty(PayrollBooks.Unremitted(data, PayrollBooks.Agency.Cra, new DateTime(2024, 7, 15)));

        PayrollBooks.UndoRemittance(data, recorded);
        Assert.Null(run.CraRemittanceExpenseId);
        Assert.Single(data.Expenses);

        PayrollBooks.RedoRemittance(data, recorded);
        Assert.Equal(3, data.Expenses.Count);
        Assert.Equal(recorded.Single(r => r.Agency == PayrollBooks.Agency.Quebec).Expense.Id, run.QuebecRemittanceExpenseId);
    }

    [Fact]
    public void RecordRemittance_LeavesAVoidedRunsCreditForTheNextRemittance()
    {
        var data = PaidRun();
        PayrollBooks.RecordRemittance(data, new DateTime(2024, 7, 15));
        new PayrollService().Void(data, data.PayRuns[0]);

        Assert.Equal(0m, PayrollBooks.Owed(data, PayrollBooks.Agency.Cra, new DateTime(2024, 7, 20)));
        Assert.Empty(PayrollBooks.RecordRemittance(data, new DateTime(2024, 7, 20)));
        Assert.DoesNotContain(data.Expenses, e => e.Total < 0);

        var next = PaidRun().PayRuns[0];
        next.Id = "PR-0003";
        next.PayDate = new DateTime(2024, 7, 26);
        next.Lines[0].ExpenseId = null;
        next.Lines[0].FederalTax = 180m;
        data.PayRuns.Add(next);

        var recorded = Assert.Single(PayrollBooks.RecordRemittance(data, new DateTime(2024, 8, 15)));

        // The next run owes $358.40 and the voided one's $258.40 comes off it.
        Assert.Equal(100m, recorded.Expense.Total);
        Assert.Equal(2, recorded.Runs.Count);
    }

    [Fact]
    public void NextRemittance_TakesAVoidedRunsCreditOff_AsRecordingTheRemittanceDoes()
    {
        var data = PaidRun();
        PayrollBooks.RecordRemittance(data, new DateTime(2024, 7, 15));
        new PayrollService().Void(data, data.PayRuns[0]);

        Assert.Equal(0m, PayrollService.NextRemittanceByAgency(data.PayRuns, new DateTime(2024, 7, 20), expenses: data.Expenses).Cra);

        var next = PaidRun().PayRuns[0];
        next.Id = "PR-0003";
        next.PayDate = new DateTime(2024, 7, 26);
        next.Lines[0].ExpenseId = null;
        next.Lines[0].FederalTax = 180m;
        data.PayRuns.Add(next);

        var today = new DateTime(2024, 8, 1);
        var due = PayrollService.NextRemittanceByAgency(data.PayRuns, today, expenses: data.Expenses).Cra;

        Assert.Equal(100m, due);
        Assert.Equal(due, Assert.Single(PayrollBooks.RecordRemittance(data, today)).Expense.Total);
    }

    [Fact]
    public void NextRemittance_LeavesOutOneAlreadyRecorded()
    {
        var data = PaidRun();
        // After May's remittance is due on 15 June, so June's pay is the next one due.
        var today = new DateTime(2024, 6, 20);
        Assert.Equal(258.4m, PayrollService.NextRemittanceByAgency(data.PayRuns, today).Cra);

        PayrollBooks.RecordRemittance(data, today);

        Assert.Equal(0m, PayrollService.NextRemittanceByAgency(data.PayRuns, today).Cra);
    }

    /// <summary>Deleting the expense that recorded a remittance makes it owing again, as the Record remittance button already treats it.</summary>
    [Fact]
    public void NextRemittance_CountsOneWhoseExpenseWasDeleted()
    {
        var data = PaidRun();
        var today = new DateTime(2024, 6, 20);
        var recorded = PayrollBooks.RecordRemittance(data, today);

        data.Expenses.Remove(recorded.Single(r => r.Agency == PayrollBooks.Agency.Cra).Expense);

        Assert.Equal(258.4m, PayrollService.NextRemittanceByAgency(data.PayRuns, today, expenses: data.Expenses).Cra);
    }

    [Fact]
    public void Charts_PutPayrollInItsOwnSlice_AndLeaveItOutOfSupplierCountries()
    {
        var data = PaidRun();
        var service = new ReportChartDataService(data, Year2024);

        Assert.Equal(814d, Assert.Single(service.GetExpenseDistribution(), p => p.Label == "Payroll").Value);
        Assert.Empty(service.GetExpensesByCountryOfDestination());
    }

    private static PayrollStatutoryLine Statutory(string name, string agencyId, string agencyName, decimal employee, decimal employer = 0m) =>
        new() { Code = name.ToLowerInvariant(), Name = name, AgencyId = agencyId, AgencyName = agencyName, Employee = employee, Employer = employer };

    private static decimal Owing(CompanyData data, DateTime date) => PayrollBooks.OwingAsOf(data, date).Sum(o => o.Amount);

    /// <summary>One approved Singapore run owing $976.50: CPF Board the employee's $600 of CPF, the employer's $360 and $10 of SDL, and MUIS $6.50 of MBMF.</summary>
    private static CompanyData SingaporeRun()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Singapore";
        var wages = Expense("EXP-W", PayDate, 2393.5m);
        data.Expenses.Add(wages);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = PayDate, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeName = "Wei", GrossPay = 3000m, NetPay = 2393.5m, ExpenseId = wages.Id,
                    Sg = new SgPayLine
                    {
                        Statutory =
                        [
                            Statutory("CPF", "cpf", "CPF Board", 600m, 360m),
                            Statutory("SDL", "cpf", "CPF Board", 0m, 10m),
                            Statutory("MBMF", "muis", "MUIS", 6.5m),
                        ]
                    }
                }
            ]
        });
        return data;
    }

    /// <summary>One approved South African run owing R1,450: SARS R1,000 of PAYE and UIF from the employee and R50 of the employer's UIF and SDL, and the pension fund R200 from each side.</summary>
    private static CompanyData SouthAfricaRun()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "South Africa";
        var wages = Expense("EXP-W", PayDate, 8800m);
        data.Expenses.Add(wages);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = PayDate, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeName = "Thandi", GrossPay = 10000m, NetPay = 8800m, ExpenseId = wages.Id,
                    Za = new ZaPayLine
                    {
                        Statutory =
                        [
                            Statutory("PAYE", "sars", "SARS", 900m),
                            Statutory("UIF", "sars", "SARS", 100m, 30m),
                            Statutory("SDL", "sars", "SARS", 0m, 20m),
                            Statutory("Pension", "fund:pension", "Staff Pension Fund", 200m, 200m),
                        ]
                    }
                }
            ]
        });
        return data;
    }

    [Fact]
    public void Singapore_OwesEachBodyUntilItsPaymentIsRecorded_AndAgainOnceThePaymentIsDeleted()
    {
        var data = SingaporeRun();
        var paidOn = new DateTime(2024, 7, 14);

        Assert.Equal(976.5m, Owing(data, paidOn));
        Assert.Equal(976.5m, Amount(Report(data, AccountingReportType.BalanceSheet), "Payroll Remittances Owing"));

        var cpf = Expense("EXP-CPF", paidOn, 970m);
        data.Expenses.Add(cpf);
        data.PayRuns[0].SgRemittanceExpenseIds = new() { ["cpf"] = cpf.Id };

        Assert.Equal(976.5m, Owing(data, paidOn.AddDays(-1)));
        Assert.Equal(6.5m, Owing(data, paidOn));
        // The payment to CPF Board isn't a second payroll cost: gross pay and the employer's $370 are.
        Assert.Equal(3370m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Overheads"));

        data.Expenses.Remove(cpf);
        Assert.Equal(976.5m, Owing(data, paidOn));
    }

    [Fact]
    public void SouthAfrica_OwesEachBodyUntilItsPaymentIsRecorded_AndAgainOnceThePaymentIsDeleted()
    {
        var data = SouthAfricaRun();
        var paidOn = new DateTime(2024, 7, 7);

        Assert.Equal(1450m, Owing(data, paidOn));
        Assert.Equal(1450m, Amount(Report(data, AccountingReportType.BalanceSheet), "Payroll Remittances Owing"));

        var sars = Expense("EXP-SARS", paidOn, 1050m);
        data.Expenses.Add(sars);
        data.PayRuns[0].ZaRemittanceExpenseIds = new() { ["sars"] = sars.Id };

        Assert.Equal(1450m, Owing(data, paidOn.AddDays(-1)));
        Assert.Equal(400m, Owing(data, paidOn));
        Assert.Equal(10250m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Overheads"));

        data.Expenses.Remove(sars);
        Assert.Equal(1450m, Owing(data, paidOn));
    }

    /// <summary>One approved Irish run owing $1,388.01: Revenue $1,238.01 of income tax and PRSI, and the PRSA provider $150 from both sides, with a $337.50 company car in the gross.</summary>
    private static CompanyData IrelandRun()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";
        var wages = Expense("EXP-W", PayDate, 3642.12m);
        data.Expenses.Add(wages);
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = PayDate, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeName = "Aoife", GrossPay = 5337.5m, NetPay = 3642.12m, ExpenseId = wages.Id,
                    Ie = new IePayLine
                    {
                        CashPay = 5000m,
                        NotionalPay = 337.5m,
                        Statutory =
                        [
                            Statutory("Income tax", "revenue", "Revenue", 1005.83m),
                            Statutory("PRSI", "revenue", "Revenue", 232.18m),
                            Statutory("PRSA", "pension:prsa", "Irish Life", 100m, 50m),
                        ]
                    }
                }
            ]
        });
        return data;
    }

    [Fact]
    public void Ireland_OwesEachBodyUntilItsPaymentIsRecorded_AndCostsNoBenefitInKind()
    {
        var data = IrelandRun();
        var paidOn = new DateTime(2024, 7, 23);

        Assert.Equal(1388.01m, Owing(data, paidOn));

        var revenue = Expense("EXP-REV", paidOn, 1238.01m);
        data.Expenses.Add(revenue);
        data.PayRuns[0].IeRemittanceExpenseIds = new() { ["revenue"] = revenue.Id };

        Assert.Equal(1388.01m, Owing(data, paidOn.AddDays(-1)));
        Assert.Equal(150m, Owing(data, paidOn));
        // The car is in the gross but was never paid out, so the wages are the cash pay and the payment to Revenue isn't a second cost.
        Assert.Equal(5000m, Amount(Report(data, AccountingReportType.IncomeStatement), "Wages and Salaries"));
        Assert.Equal(5050m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Overheads"));

        data.Expenses.Remove(revenue);
        Assert.Equal(1388.01m, Owing(data, paidOn));
    }

    [Fact]
    public void ExpenseIds_HoldTheIrishPayments()
    {
        var data = IrelandRun();
        data.PayRuns[0].IeRemittanceExpenseIds = new() { ["revenue"] = "EXP-REV", ["pension:prsa"] = "EXP-PRSA" };

        Assert.Superset(new HashSet<string> { "EXP-W", "EXP-REV", "EXP-PRSA" }, PayrollBooks.ExpenseIds(data));
    }

    [Fact]
    public void ExpenseIds_HoldTheSouthAfricanAndSingaporePayments()
    {
        var data = SingaporeRun();
        data.PayRuns[0].SgRemittanceExpenseIds = new() { ["cpf"] = "EXP-CPF", ["muis"] = "EXP-MUIS" };
        var southAfrica = SouthAfricaRun().PayRuns[0];
        southAfrica.Id = "PR-0002";
        southAfrica.ZaRemittanceExpenseIds = new() { ["sars"] = "EXP-SARS", ["fund:pension"] = "EXP-FUND" };
        data.PayRuns.Add(southAfrica);

        var ids = PayrollBooks.ExpenseIds(data);

        Assert.Superset(new HashSet<string> { "EXP-W", "EXP-CPF", "EXP-MUIS", "EXP-SARS", "EXP-FUND" }, ids);
    }

    #endregion

    #region Equity

    [Fact]
    public void Equity_RetainedEarningsAreTheProfitToDate_AndOwnersEquityTheRest()
    {
        var data = new CompanyData();
        data.Revenues.Add(new Revenue { Id = "SAL-1", Date = new DateTime(2023, 5, 1), OriginalCurrency = "USD", Total = 100m });
        data.Expenses.Add(Expense("EXP-1", new DateTime(2024, 3, 1), 30m));
        data.Assets.Add(new FixedAsset { Id = "AST-1", Name = "Lot", Type = AssetType.Land, PurchaseDate = new DateTime(2020, 1, 1), Cost = 5000m, Currency = "USD" });

        var result = Report(data, AccountingReportType.BalanceSheet);

        Assert.Equal(70m, Amount(result, "Retained Earnings"));
        Assert.Equal(5000m, Amount(result, "Owner's Equity"));
        Assert.Equal(Amount(result, "TOTAL ASSETS"), Amount(result, "TOTAL LIABILITIES & EQUITY"));
    }

    #endregion

    #region Returns

    private static Revenue Sale(RevenuePaymentStatus status = RevenuePaymentStatus.Paid, string? invoiceId = null) => new()
    {
        Id = "SAL-1", Date = new DateTime(2024, 3, 1), OriginalCurrency = "USD", Total = 113m, Amount = 100m, TaxAmount = 13m,
        PaymentStatus = status, InvoiceId = invoiceId, CustomerId = "CUS-1",
        LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100m }]
    };

    private static Return ReturnOf(string id, string type) => new()
    {
        Id = "RET-1", OriginalTransactionId = id, ReturnType = type, ReturnDate = new DateTime(2024, 3, 10),
        RefundAmount = 113m, Status = ReturnStatus.Completed
    };

    [Fact]
    public void ReturnedSale_RefundsRevenueTaxAndCash()
    {
        var data = new CompanyData();
        data.Revenues.Add(Sale());
        var returnRecord = ReturnOf("SAL-1", "Customer");
        data.Returns.Add(returnRecord);

        var refund = ReturnRefunds.Record(data, returnRecord);

        var payment = Assert.Single(data.Payments);
        Assert.Same(payment, refund!.Payment);
        Assert.Equal(-113m, payment.Amount);
        Assert.Equal(13m, payment.RefundTaxAmount);
        Assert.Equal(payment.Id, returnRecord.RefundRecordId);

        Assert.Equal(0m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Revenue"));
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.TaxSummary), "NET TAX LIABILITY"));
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.BalanceSheet), "Cash (Estimated)"));
    }

    [Fact]
    public void ReturnedPartOfASale_GivesBackPartOfItsTax()
    {
        var data = new CompanyData();
        data.Revenues.Add(Sale());
        var returnRecord = ReturnOf("SAL-1", "Customer");
        returnRecord.RefundAmount = 56.5m;

        var payment = ReturnRefunds.Record(data, returnRecord)!.Payment!;

        Assert.Equal(-56.5m, payment.Amount);
        Assert.Equal(6.5m, payment.RefundTaxAmount);
    }

    [Fact]
    public void ReturnedSale_NothingPaid_RecordsACreditNote_AndNoCash()
    {
        var data = new CompanyData();
        data.Revenues.Add(Sale(RevenuePaymentStatus.Unpaid));
        var returnRecord = ReturnOf("SAL-1", "Customer");

        var refund = ReturnRefunds.Record(data, returnRecord)!;

        Assert.Null(refund.Payment);
        Assert.True(refund.CreditNote!.IsCreditNote);
        Assert.Equal(-113m, refund.CreditNote.Amount);
        Assert.Equal(13m, refund.CreditNote.RefundTaxAmount);
        Assert.Equal(refund.CreditNote.Id, returnRecord.CreditNoteId);
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Revenue"));
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.BalanceSheet), "Cash (Estimated)"));
    }

    [Fact]
    public void ReturnedSale_PaidOnline_LeavesTheRefundToThePaymentProvider()
    {
        var data = new CompanyData();
        data.Invoices.Add(new Invoice { Id = "INV-1", OriginalCurrency = "USD", Total = 113m, TaxAmount = 13m, AmountPaid = 113m, Status = InvoiceStatus.Paid });
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = 113m, OriginalCurrency = "USD", Source = PaymentSource.Online });
        data.Revenues.Add(Sale(invoiceId: "INV-1"));

        Assert.Null(ReturnRefunds.Record(data, ReturnOf("SAL-1", "Customer")));
        Assert.Single(data.Payments);
    }

    [Fact]
    public void ReturnedSale_OnAnInvoice_ShowsTheInvoiceRefunded_AndUndoPutsItBack()
    {
        var data = new CompanyData();
        var invoice = new Invoice { Id = "INV-1", OriginalCurrency = "USD", Total = 113m, TaxAmount = 13m, Status = InvoiceStatus.Sent };
        data.Invoices.Add(invoice);
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = "INV-1", Amount = 113m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        data.Revenues.Add(Sale(invoiceId: "INV-1"));

        var refund = ReturnRefunds.Record(data, ReturnOf("SAL-1", "Customer"));
        Assert.Equal(InvoiceStatus.Refunded, invoice.Status);

        ReturnRefunds.Remove(data, refund!);
        Assert.Equal(InvoiceStatus.Paid, invoice.Status);
        Assert.Single(data.Payments);
    }

    [Fact]
    public void ReturnedPurchase_RecordsASupplierCredit_OffExpensesAndTheTaxClaimedBack()
    {
        var data = new CompanyData();
        data.Expenses.Add(Expense("EXP-1", new DateTime(2024, 3, 1), 113m, 13m));
        var returnRecord = ReturnOf("EXP-1", "Expense");

        var credit = ReturnRefunds.Record(data, returnRecord)!.Expense!;

        Assert.Equal(-113m, credit.Total);
        Assert.Equal(-13m, credit.TaxAmount);
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Operating Expenses"));
        Assert.Equal(0m, Amount(Report(data, AccountingReportType.TaxSummary), "NET TAX LIABILITY"));
    }

    [Fact]
    public void ReturnedStock_TakesBackThePstItsPurchaseCounted()
    {
        // British Columbia: the 7% PST on stock bought is an expense, and returning the stock takes it back off.
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "BC";
        var purchase = Expense("EXP-1", new DateTime(2024, 3, 1), 112m, 12m);
        purchase.LineItems[0].IsStockPurchase = true;
        data.Expenses.Add(purchase);
        var returnRecord = ReturnOf("EXP-1", "Expense");
        returnRecord.RefundAmount = 112m;

        ReturnRefunds.Record(data, returnRecord);

        Assert.Equal(0m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Operating Expenses"));
    }

    [Fact]
    public void SupplierCredit_GivesBackOnlyTheTaxItsPurchaseClaimed()
    {
        // In British Columbia only the 5% GST of the 12% tax is claimed back.
        var data = new CompanyData();
        var purchase = Expense("EXP-1", new DateTime(2024, 3, 1), 112m, 12m);
        data.Expenses.Add(purchase);
        var returnRecord = ReturnOf("EXP-1", "Expense");
        returnRecord.RefundAmount = 112m;

        var credit = ReturnRefunds.Record(data, returnRecord)!.Expense!;
        var rule = PurchaseTax.RuleFor("Canada", "BC");

        Assert.Equal(5m, PurchaseTax.Claimable(purchase, rule));
        Assert.Equal(-5m, PurchaseTax.Claimable(credit, rule));
    }

    #endregion
}

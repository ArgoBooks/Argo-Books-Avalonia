using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Rentals;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// An expense or a sale can be given the number a business already uses for it, and its id is what
/// other records point at. A rename that misses one of them leaves a receipt, a payment or a pay run
/// pointing at a record that no longer exists, which is silent and only shows up much later.
/// </summary>
public class TransactionIdRenameTests
{
    private static CompanyManager OpenCompany(CompanyData data) =>
        CompanyManager.CreateForTesting(data);

    [Fact]
    public void RenamingASale_CarriesEveryRecordThatPointsAtIt()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "REV-1", Amount = 100m };
        data.Revenues.Add(revenue);

        data.Payments.Add(new Payment { Id = "PAY-1", RevenueId = "REV-1" });
        data.Rentals.Add(new RentalRecord { Id = "REN-1", RevenueId = "REV-1" });
        data.Receipts.Add(new Receipt { Id = "RCP-1", TransactionId = "REV-1" });
        data.Returns.Add(new Return { Id = "RET-1", OriginalTransactionId = "REV-1" });
        data.PendingConversions.Add(new PendingConversion { TransactionId = "REV-1", TransactionType = "Revenue" });
        data.Invoices.Add(new Invoice
        {
            Id = "INV-1",
            LineItems = { new LineItem { Description = "Work", RevenueRecordId = "REV-1" } }
        });
        data.BankImportSessions.Add(new BankImportSession
        {
            Lines = { new BankStatementLine { MatchedRecordId = "REV-1", MatchedRecordType = BookRecordType.Revenue } }
        });

        OpenCompany(data).ChangeRevenueId(revenue, "2026-0042");

        Assert.Equal("2026-0042", revenue.Id);
        Assert.Equal("2026-0042", data.Payments[0].RevenueId);
        Assert.Equal("2026-0042", data.Rentals[0].RevenueId);
        Assert.Equal("2026-0042", data.Receipts[0].TransactionId);
        Assert.Equal("2026-0042", data.Returns[0].OriginalTransactionId);
        Assert.Equal("2026-0042", data.PendingConversions[0].TransactionId);
        Assert.Equal("2026-0042", data.Invoices[0].LineItems[0].RevenueRecordId);
        Assert.Equal("2026-0042", data.BankImportSessions[0].Lines[0].MatchedRecordId);
    }

    [Fact]
    public void RenamingAnExpense_CarriesEveryRecordThatPointsAtIt()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-1", Amount = 50m };
        data.Expenses.Add(expense);

        data.Receipts.Add(new Receipt { Id = "RCP-1", TransactionId = "PUR-1" });
        data.Returns.Add(new Return { Id = "RET-1", OriginalTransactionId = "PUR-1" });
        data.PendingConversions.Add(new PendingConversion { TransactionId = "PUR-1", TransactionType = "Expense" });
        data.PayRuns.Add(new PayRun { Id = "RUN-1", Lines = { new PayRunLine { ExpenseId = "PUR-1" } } });
        data.BankImportSessions.Add(new BankImportSession
        {
            Lines = { new BankStatementLine { MatchedRecordId = "PUR-1", MatchedRecordType = BookRecordType.Expense } }
        });

        OpenCompany(data).ChangeExpenseId(expense, "BILL-77");

        Assert.Equal("BILL-77", expense.Id);
        Assert.Equal("BILL-77", data.Receipts[0].TransactionId);
        Assert.Equal("BILL-77", data.Returns[0].OriginalTransactionId);
        Assert.Equal("BILL-77", data.PendingConversions[0].TransactionId);
        Assert.Equal("BILL-77", data.PayRuns[0].Lines[0].ExpenseId);
        Assert.Equal("BILL-77", data.BankImportSessions[0].Lines[0].MatchedRecordId);
    }

    /// <summary>A pay run says which expense paid its remittance, and a purchase return which expense is its supplier credit.</summary>
    [Fact]
    public void RenamingARemittanceOrSupplierCredit_CarriesThePayRunAndReturn()
    {
        var data = new CompanyData();
        var remittance = new Expense { Id = "EXP-9", Amount = 300m };
        var credit = new Expense { Id = "EXP-10", Amount = -40m };
        data.Expenses.AddRange([remittance, credit]);
        data.PayRuns.Add(new PayRun { Id = "RUN-1", CraRemittanceExpenseId = "EXP-9", QuebecRemittanceExpenseId = "EXP-9" });
        data.Returns.Add(new Return { Id = "RET-1", ReturnType = "Expense", RefundRecordId = "EXP-10" });
        var manager = OpenCompany(data);

        manager.ChangeExpenseId(remittance, "CRA-2026-06");
        manager.ChangeExpenseId(credit, "CR-7");

        Assert.Equal("CRA-2026-06", data.PayRuns[0].CraRemittanceExpenseId);
        Assert.Equal("CRA-2026-06", data.PayRuns[0].QuebecRemittanceExpenseId);
        Assert.Equal("CR-7", data.Returns[0].RefundRecordId);
    }

    /// <summary>A US pay run names the expense that paid each agency, and a missed rename shows the remittance owing again.</summary>
    [Fact]
    public void RenamingAUsRemittance_CarriesThePayRun_AndUndoingTheRenameTakesItBack()
    {
        var data = new CompanyData();
        var irs = new Expense { Id = "EXP-0042", Amount = 900m };
        data.Expenses.Add(irs);
        data.PayRuns.Add(new PayRun
        {
            Id = "RUN-1",
            UsRemittanceExpenseIds = new Dictionary<string, string> { ["irs"] = "EXP-0042", ["state:CA"] = "EXP-0043" }
        });
        var manager = OpenCompany(data);

        manager.ChangeExpenseId(irs, "EXP-IRS-Q1");
        Assert.Equal("EXP-IRS-Q1", data.PayRuns[0].UsRemittanceExpenseIds!["irs"]);
        Assert.Equal("EXP-0043", data.PayRuns[0].UsRemittanceExpenseIds!["state:CA"]);

        manager.ChangeExpenseId(irs, "EXP-0042");
        Assert.Equal("EXP-0042", data.PayRuns[0].UsRemittanceExpenseIds!["irs"]);
    }

    [Fact]
    public void RenamingAnExpense_LeavesASaleRefundWithTheSameIdAlone()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "T-1", Amount = 50m };
        data.Expenses.Add(expense);
        data.Returns.Add(new Return { Id = "RET-1", ReturnType = "Revenue", RefundRecordId = "T-1" });

        OpenCompany(data).ChangeExpenseId(expense, "T-2");

        Assert.Equal("T-1", data.Returns[0].RefundRecordId);
    }

    /// <summary>
    /// A sale and an expense can hold the same id, and a bank line or a pending conversion says
    /// which kind it matched, so renaming one must leave the other's references alone.
    /// </summary>
    [Fact]
    public void RenamingASale_LeavesAnExpenseWithTheSameIdAlone()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "T-1", Amount = 100m };
        data.Revenues.Add(revenue);
        data.Expenses.Add(new Expense { Id = "T-1", Amount = 50m });

        data.PendingConversions.Add(new PendingConversion { TransactionId = "T-1", TransactionType = "Expense" });
        data.BankImportSessions.Add(new BankImportSession
        {
            Lines = { new BankStatementLine { MatchedRecordId = "T-1", MatchedRecordType = BookRecordType.Expense } }
        });

        OpenCompany(data).ChangeRevenueId(revenue, "T-2");

        Assert.Equal("T-2", revenue.Id);
        Assert.Equal("T-1", data.Expenses[0].Id);
        Assert.Equal("T-1", data.PendingConversions[0].TransactionId);
        Assert.Equal("T-1", data.BankImportSessions[0].Lines[0].MatchedRecordId);
    }

    /// <summary>
    /// The stock a sale moved is recorded as adjustments naming it, and the inventory service reads
    /// them back when the sale is edited. Left behind by a rename, the edit cannot tell what the sale
    /// already moved and moves the stock a second time.
    /// </summary>
    [Fact]
    public void RenamingASale_CarriesTheStockItMoved()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "REV-1", Amount = 100m };
        data.Revenues.Add(revenue);
        data.StockAdjustments.Add(new StockAdjustment { Id = "ADJ-1", ReferenceNumber = "REV-1", IsAutoGenerated = true });
        data.StockAdjustments.Add(new StockAdjustment { Id = "ADJ-2", ReferenceNumber = "REV-1", IsAutoGenerated = false });

        OpenCompany(data).ChangeRevenueId(revenue, "SALE-9");

        Assert.Equal("SALE-9", data.StockAdjustments[0].ReferenceNumber);

        // One entered by hand that happens to quote the old number is the user's text, not a link.
        Assert.Equal("REV-1", data.StockAdjustments[1].ReferenceNumber);
    }

    [Fact]
    public void RenamingToAnIdAnotherRecordHolds_IsRefused()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "REV-1" };
        data.Revenues.Add(revenue);
        data.Revenues.Add(new Revenue { Id = "REV-2" });

        var manager = OpenCompany(data);

        Assert.Throws<InvalidOperationException>(() => manager.ChangeRevenueId(revenue, "REV-2"));
        Assert.Equal("REV-1", revenue.Id);
    }

    /// <summary>
    /// Undoing an edit renames the record back through the same method rather than writing the old
    /// id onto it, so everything pointing at it has to come back with it.
    /// </summary>
    [Fact]
    public void RenamingBackAgain_PutsEveryReferenceBack()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "REV-1", Amount = 100m };
        data.Revenues.Add(revenue);
        data.Payments.Add(new Payment { Id = "PAY-1", RevenueId = "REV-1" });
        data.Receipts.Add(new Receipt { Id = "RCP-1", TransactionId = "REV-1" });
        data.StockAdjustments.Add(new StockAdjustment { Id = "ADJ-1", ReferenceNumber = "REV-1", IsAutoGenerated = true });

        var manager = OpenCompany(data);
        manager.ChangeRevenueId(revenue, "SALE-9");
        manager.ChangeRevenueId(revenue, "REV-1");

        Assert.Equal("REV-1", revenue.Id);
        Assert.Equal("REV-1", data.Payments[0].RevenueId);
        Assert.Equal("REV-1", data.Receipts[0].TransactionId);
        Assert.Equal("REV-1", data.StockAdjustments[0].ReferenceNumber);
    }

    [Fact]
    public void RenamingToNothing_IsRefused()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-1" };
        data.Expenses.Add(expense);

        var manager = OpenCompany(data);

        Assert.Throws<ArgumentException>(() => manager.ChangeExpenseId(expense, "   "));
        Assert.Equal("PUR-1", expense.Id);
    }

    [Fact]
    public void RenamingToTheSameId_ChangesNothing()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-1" };
        data.Expenses.Add(expense);
        data.Receipts.Add(new Receipt { Id = "RCP-1", TransactionId = "PUR-1" });

        OpenCompany(data).ChangeExpenseId(expense, "PUR-1");

        Assert.Equal("PUR-1", expense.Id);
        Assert.Equal("PUR-1", data.Receipts[0].TransactionId);
    }

    /// <summary>A purchase marked lost or damaged is named by its id on the loss record, which is what shows it as lost.</summary>
    [Fact]
    public void RenamingAnExpense_CarriesItsLostOrDamagedRecord()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-1", Amount = 50m };
        data.Expenses.Add(expense);
        data.LostDamaged.Add(new LostDamaged { Id = "LOS-1", InventoryItemId = "PUR-1" });

        OpenCompany(data).ChangeExpenseId(expense, "BILL-77");

        Assert.Equal("BILL-77", data.LostDamaged[0].InventoryItemId);
    }

    /// <summary>A trip paid by Pay back names the expense, so a rename that misses it shows the trip as owed and pays it twice.</summary>
    [Fact]
    public void RenamingAPayBackExpense_KeepsItsTripsPaid()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "EXP-2026-00109", Amount = 109.50m };
        data.Expenses.Add(expense);
        data.Cars.Add(new Car { Id = "CAR-00001", Name = "Corolla", Kind = CarKind.Personal, OwnerName = "Sam Lee" });
        var trip = new Trip
        {
            Id = "TRP-00001", CarId = "CAR-00001", Date = new DateTime(2026, 1, 10), Distance = 150m,
            PaidByExpenseId = "EXP-2026-00109", PaidAmount = 109.50m
        };
        data.Trips.Add(trip);
        var manager = OpenCompany(data);

        manager.ChangeExpenseId(expense, "MIL-SAM-JAN");

        Assert.Equal("MIL-SAM-JAN", trip.PaidByExpenseId);
        Assert.True(MileagePayback.IsPaid(data, trip));

        manager.ChangeExpenseId(expense, "EXP-2026-00109");

        Assert.Equal("EXP-2026-00109", trip.PaidByExpenseId);
        Assert.True(MileagePayback.IsPaid(data, trip));
    }

    [Fact]
    public void RenamingAnExpense_LeavesALossOnASaleWithTheSameIdAlone()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "T-1", Amount = 50m };
        data.Expenses.Add(expense);
        data.Revenues.Add(new Revenue { Id = "T-1", Amount = 80m });
        data.LostDamaged.Add(new LostDamaged { Id = "LOS-1", InventoryItemId = "T-1" });

        OpenCompany(data).ChangeExpenseId(expense, "T-2");

        Assert.Equal("T-1", data.LostDamaged[0].InventoryItemId);
    }

    /// <summary>A late CMP-08's interest, a salary TDS challan and a GSTR-2B choice each name the expense, and a rename that misses one files the interest twice, loses the challan or drops the match.</summary>
    [Fact]
    public void RenamingAnExpense_CarriesItsIndiaLinks()
    {
        var data = new CompanyData();
        var expense = new Expense { Id = "PUR-1", Amount = 50m };
        data.Expenses.Add(expense);
        data.GstFiledReturns = [new GstFiledReturn { Id = "GFR-1", ReturnId = "cmp-08", InterestExpenseId = "PUR-1" }];
        data.IndiaPayrollFilings = new IndiaPayrollFilingRecords
        {
            SalaryTdsChallans = [new IndiaSalaryTdsChallan { Month = new DateTime(2026, 11, 1), ExpenseId = "PUR-1", Amount = 4_200m }]
        };
        data.Gstr2bStatements =
        [
            new Gstr2bStatement
            {
                Id = "G2B-1",
                Choices =
                [
                    new Gstr2bChoice { Key = "Invoice:27AAACR5055K1Z7:INV12", Kind = Gstr2bChoiceKind.Link, ExpenseId = "PUR-1" },
                    new Gstr2bChoice { Key = "exp:PUR-1", Kind = Gstr2bChoiceKind.Wait },
                    new Gstr2bChoice { Key = "exp:PUR-10", Kind = Gstr2bChoiceKind.Wait }
                ]
            }
        ];

        OpenCompany(data).ChangeExpenseId(expense, "BILL-77");

        Assert.Equal("BILL-77", data.GstFiledReturns[0].InterestExpenseId);
        Assert.Equal("BILL-77", data.IndiaPayrollFilings.SalaryTdsChallans[0].ExpenseId);
        var choices = data.Gstr2bStatements[0].Choices;
        Assert.Equal("BILL-77", choices[0].ExpenseId);
        Assert.Equal("Invoice:27AAACR5055K1Z7:INV12", choices[0].Key);
        Assert.Equal("exp:BILL-77", choices[1].Key);
        Assert.Equal("exp:PUR-10", choices[2].Key);
    }

    /// <summary>A debit note records the sale it added, and a filed GSTR-1 names a sale without an invoice by its id, so both follow a rename.</summary>
    [Fact]
    public void RenamingASale_CarriesItsIndiaLinks()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "REV-1", Amount = 100m };
        data.Revenues.Add(revenue);
        data.CorrectionNotes = [new CorrectionNote { Id = "GSN-1", Kind = DocumentKind.DebitNote, InvoiceId = "INV-1", CustomerId = "CUS-1", RevenueId = "REV-1" }];
        data.GstFiledReturns =
        [
            new GstFiledReturn
            {
                Id = "GFR-1", ReturnId = "gstr-1",
                Lines = [new GstFiledLine { Key = "doc:REV-1", Label = "REV-1", Document = true }, new GstFiledLine { Key = "doc:REV-10", Label = "REV-10", Document = true }]
            }
        ];

        OpenCompany(data).ChangeRevenueId(revenue, "2026-0042");

        Assert.Equal("2026-0042", data.CorrectionNotes[0].RevenueId);
        Assert.Equal(["doc:2026-0042", "doc:REV-10"], data.GstFiledReturns[0].Lines.Select(l => l.Key));
    }

    /// <summary>An invoice and a sale can share an id, and the filed GSTR-1 line then belongs to the invoice.</summary>
    [Fact]
    public void RenamingASale_LeavesTheFiledIndiaLineOfAnInvoiceWithTheSameIdAlone()
    {
        var data = new CompanyData();
        var revenue = new Revenue { Id = "T-1", Amount = 100m };
        data.Revenues.Add(revenue);
        data.Invoices.Add(new Invoice { Id = "T-1" });
        data.GstFiledReturns = [new GstFiledReturn { Id = "GFR-1", ReturnId = "gstr-1", Lines = [new GstFiledLine { Key = "doc:T-1", Document = true }] }];

        OpenCompany(data).ChangeRevenueId(revenue, "T-2");

        Assert.Equal("doc:T-1", data.GstFiledReturns[0].Lines[0].Key);
    }
}

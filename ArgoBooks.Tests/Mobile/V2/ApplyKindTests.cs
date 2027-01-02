using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Shared.Sync.V2;
using Xunit;

namespace ArgoBooks.Tests.Mobile.V2;

/// <summary>trip.add, receipt.attach, payment.record and the invoice ops, each booked the desktop's way or refused with its code.</summary>
public class ApplyKindTests
{
    #region trip.add

    [Fact]
    public void TripAdd_BooksATripOnTheMainCar()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.TripAdd, new TripAddData
        {
            Date = new DateOnly(2026, 11, 3), WhereTo = " Client site ", Purpose = "Install", Distance = 42.345m
        });

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        var trip = Assert.Single(data.Trips);
        Assert.Equal(MileageLog.EnsureMainCar(data).Id, trip.CarId);
        Assert.Single(data.Cars);
        Assert.Equal(MileageLog.RoundDistance(42.345m), trip.Distance);
        Assert.Equal("Client site", trip.WhereTo);
        Assert.Equal(new DateTime(2026, 11, 3), trip.Date);
        Assert.Equal(op.OpId, trip.PhoneUid);
        var result = Assert.Single(batch.Items).Result!;
        Assert.Equal(PhoneRecordKinds.Trip, result.RecordKind);
        Assert.Equal(trip.Id, result.RecordId);
    }

    [Fact]
    public void TripAdd_ForACarNoLongerInTheBooks_IsNotFound_AndANoDistanceTripIsInvalid()
    {
        var data = ApplyKit.Company();
        var gone = ApplyKit.Op(PhoneOpKinds.TripAdd, new TripAddData
        {
            Date = new DateOnly(2026, 11, 3), WhereTo = "Depot", Purpose = "Pickup", Distance = 10m, CarId = "CAR-404"
        });
        var zero = ApplyKit.Op(PhoneOpKinds.TripAdd, new TripAddData
        {
            Date = new DateOnly(2026, 11, 3), WhereTo = "Depot", Purpose = "Pickup", Distance = 0m
        });

        ApplyKit.Apply(data, ApplyKit.Item(1, gone), ApplyKit.Item(2, zero));

        Assert.Empty(data.Trips);
        Assert.Empty(data.Cars);
        Assert.Equal(PhoneOpCodes.NotFound, data.PhoneSync.RecentResults.Single(r => r.OpId == gone.OpId).Code);
        Assert.Equal(PhoneOpCodes.Invalid, data.PhoneSync.RecentResults.Single(r => r.OpId == zero.OpId).Code);
    }

    #endregion

    #region receipt.attach

    [Fact]
    public void ReceiptAttach_AddsThePhotoToAnExpense_ThenASecondPhotoIsAConflict()
    {
        var data = ApplyKit.Company();
        data.Expenses.Add(new Expense { Id = "PUR-2026-11-001", Date = new DateTime(2026, 11, 2), Description = "Fuel", Total = 80m, Amount = 80m });
        var first = Attach("PUR-2026-11-001", "expense");
        var second = Attach("PUR-2026-11-001", "expense");

        ApplyKit.Apply(data, ApplyKit.Item(1, first), ApplyKit.Item(2, second));

        var receipt = Assert.Single(data.Receipts);
        var expense = data.Expenses.Single();
        Assert.Equal(receipt.Id, expense.ReceiptId);
        Assert.Equal(expense.Id, receipt.TransactionId);
        Assert.Equal("Expense", receipt.TransactionType);
        Assert.Equal(80m, receipt.Amount);
        Assert.Equal(first.OpId, receipt.PhoneUid);
        Assert.Equal(PhoneOpStatus.Booked, data.PhoneSync.RecentResults.Single(r => r.OpId == first.OpId).Status);
        Assert.Equal(PhoneOpCodes.Conflict, data.PhoneSync.RecentResults.Single(r => r.OpId == second.OpId).Code);
    }

    [Fact]
    public void ReceiptAttach_ToADeletedSale_IsNotFound()
    {
        var data = ApplyKit.Company();

        ApplyKit.Apply(data, ApplyKit.Item(1, Attach("SAL-2026-11-001", "revenue")));

        Assert.Empty(data.Receipts);
        Assert.Equal(PhoneOpCodes.NotFound, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    private static PhoneOp Attach(string id, string kind) => ApplyKit.Op(PhoneOpKinds.ReceiptAttach, new ReceiptAttachData
    {
        TransactionId = id,
        TransactionKind = kind,
        Receipt = new PhoneReceiptFile { FileName = "fuel.jpg", MimeType = "image/jpeg", Base64 = ApplyKit.Photo() }
    });

    #endregion

    #region payment.record

    [Fact]
    public void PaymentRecord_AddsThePayment_AndTheInvoiceOwesWhatTheDesktopWorksOut()
    {
        var data = ApplyKit.Company("EUR");
        data.Invoices.Add(Invoice("INV-1", 500m, "EUR"));
        data.Revenues.Add(new Revenue { Id = "SAL-1", InvoiceId = "INV-1", PaymentStatus = RevenuePaymentStatus.Unpaid });
        var op = Pay("INV-1", 200m);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, op));

        var payment = Assert.Single(data.Payments);
        Assert.Equal("INV-1", payment.InvoiceId);
        Assert.Equal("CUS-001", payment.CustomerId);
        Assert.Equal(200m, payment.Amount);
        Assert.Equal("EUR", payment.OriginalCurrency);
        Assert.Equal(PaymentMethod.BankTransfer, payment.PaymentMethod);
        Assert.Equal(op.OpId, payment.PhoneUid);
        Assert.Equal(250m, payment.AmountUSD);

        var invoice = data.Invoices.Single();
        var expected = Invoice("INV-1", 500m, "EUR");
        InvoiceTotalsService.Recalculate(expected, data.Payments);
        Assert.Equal(expected.AmountPaid, invoice.AmountPaid);
        Assert.Equal(expected.Balance, invoice.Balance);
        Assert.Equal(expected.Status, invoice.Status);
        Assert.Equal(300m, InvoiceTotalsService.Owes(invoice, data.Payments));
        Assert.Contains("INV-1", batch.TouchedInvoiceIds);
        Assert.Equal(RevenuePaymentStatus.Unpaid, data.Revenues.Single().PaymentStatus);
    }

    [Fact]
    public void PaymentRecord_ThatPaysItOff_MarksTheLinkedSalePaid()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Revenues.Add(new Revenue { Id = "SAL-1", InvoiceId = "INV-1", PaymentStatus = RevenuePaymentStatus.Unpaid });

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 500m)));

        Assert.True(data.Invoices.Single().IsPaidInFull);
        Assert.Equal(RevenuePaymentStatus.Paid, data.Revenues.Single().PaymentStatus);
    }

    [Fact]
    public void PaymentRecord_MoreThanTheInvoiceOwes_IsRejectedAsAnOverpayment()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-1", Amount = 450m, AmountUSD = 450m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(data.Invoices[0], data.Payments);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 60m)));

        Assert.Single(data.Payments);
        Assert.Equal(PhoneItemOutcome.Rejected, Assert.Single(batch.Items).Outcome);
        var result = Assert.Single(data.PhoneSync.RecentResults);
        Assert.Equal(PhoneOpCodes.Overpayment, result.Code);
        Assert.Contains("50", result.Message);
        Assert.Empty(batch.TouchedInvoiceIds);
    }

    [Fact]
    public void PaymentRecord_OnAPaidInvoice_IsAlreadyPaid()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-1", Amount = 500m, AmountUSD = 500m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(data.Invoices[0], data.Payments);

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 10m)));

        Assert.Single(data.Payments);
        Assert.Equal(PhoneOpCodes.AlreadyPaid, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    [Fact]
    public void PaymentRecord_AfterTheComputerRecordedAPaymentThePhoneDidntSee_IsHeldForALook()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-1", Amount = 100m, AmountUSD = 100m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(data.Invoices[0], data.Payments);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 100m, balance: 500m, seen: [])));

        Assert.Single(data.Payments);
        Assert.Equal(PhoneItemOutcome.Held, Assert.Single(batch.Items).Outcome);
        var held = Assert.Single(data.PhoneSync.Held);
        Assert.Equal(PhoneOpCodes.PaymentRecorded, held.Reason);
        Assert.Equal("A payment was recorded on your computer since this one; check it.", held.Message);
    }

    [Fact]
    public void PaymentRecord_AfterPaymentsThePhoneSawOrAPhoneMade_IsBooked()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-1", Amount = 100m, AmountUSD = 100m, OriginalCurrency = "USD" });
        data.Payments.Add(new Payment { Id = "PAY-002", InvoiceId = "INV-1", Amount = 50m, AmountUSD = 50m, OriginalCurrency = "USD", PhoneUid = "op-earlier" });
        data.Payments.Add(new Payment { Id = "PAY-003", InvoiceId = "INV-2", Amount = 20m, AmountUSD = 20m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(data.Invoices[0], data.Payments);

        var batch = ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 100m, balance: 400m, seen: ["PAY-001"])));

        Assert.Equal(PhoneItemOutcome.Booked, Assert.Single(batch.Items).Outcome);
        Assert.Equal(4, data.Payments.Count);
    }

    [Fact]
    public void PaymentRecord_OnAnInvoiceTheComputerPaidSinceThePhoneLooked_IsAlreadyPaid()
    {
        var data = ApplyKit.Company();
        data.Invoices.Add(Invoice("INV-1", 500m));
        data.Payments.Add(new Payment { Id = "PAY-001", InvoiceId = "INV-1", Amount = 500m, AmountUSD = 500m, OriginalCurrency = "USD" });
        InvoiceTotalsService.Recalculate(data.Invoices[0], data.Payments);

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 500m, balance: 500m, seen: [])));

        Assert.Empty(data.PhoneSync.Held);
        Assert.Equal(PhoneOpCodes.AlreadyPaid, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    [Fact]
    public void PaymentRecord_ForADeletedInvoice_IsNotFound()
    {
        var data = ApplyKit.Company();

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-404", 10m)));

        Assert.Empty(data.Payments);
        Assert.Equal(PhoneOpCodes.NotFound, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    [Fact]
    public void PaymentRecord_OnADraft_IsAConflict()
    {
        var data = ApplyKit.Company();
        var draft = Invoice("INV-1", 500m);
        draft.Status = InvoiceStatus.Draft;
        data.Invoices.Add(draft);

        ApplyKit.Apply(data, ApplyKit.Item(1, Pay("INV-1", 10m)));

        Assert.Empty(data.Payments);
        Assert.Equal(PhoneOpCodes.Conflict, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    // A cash-basis return counts the tax each payment pays on the day it is made, so a payment dated in a filed return would change it.
    [Fact]
    public void PaymentRecord_DatedInAFiledCashBasisReturn_IsAConflict()
    {
        var rules = ArgoBooks.Tests.Services.SalesTax.SalesTaxTestRules.Service();
        var data = ApplyKit.Company("EUR");
        var zz = new TaxRegistration { Id = "zz", Country = "ZZ", AgencyId = "zz-tax", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, CashBasis = true };
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(zz);
        var invoice = Invoice("INV-1", 1200m, "EUR");
        invoice.IssueDate = new DateTime(2026, 8, 3);
        invoice.TaxAmount = 200m;
        invoice.TaxParts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve("ZZ:standard", invoice.IssueDate)!, 1000m, amountIncludesTax: false);
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "SAL-1", InvoiceId = "INV-1", Date = invoice.IssueDate, OriginalCurrency = "EUR", Total = 1200m, TaxAmount = 200m,
            TaxCodeId = "ZZ:standard", TaxParts = invoice.TaxParts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Unpaid
        });
        var q3 = SalesTaxReturns.NewFiling(data, zz, new SalesTaxPeriods.Period(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), null), rules);
        q3.Id = "STX-001";
        data.SalesTaxFilings.Add(q3);
        var september = PayOn("INV-1", 600m, new DateOnly(2026, 9, 20));
        var october = PayOn("INV-1", 600m, new DateOnly(2026, 10, 5));

        ApplyKit.Apply(ApplyKit.Applier(data, rules: rules), ApplyKit.Item(1, september), ApplyKit.Item(2, october));

        Assert.Equal(PhoneOpCodes.Conflict, data.PhoneSync.RecentResults.Single(r => r.OpId == september.OpId).Code);
        Assert.Equal(new DateTime(2026, 10, 5), Assert.Single(data.Payments).Date);
    }

    private static PhoneOp PayOn(string invoiceId, decimal amount, DateOnly date) =>
        ApplyKit.Op(PhoneOpKinds.PaymentRecord, new PaymentRecordData { InvoiceId = invoiceId, Date = date, Amount = amount, PaymentMethod = "BankTransfer" });

    private static Invoice Invoice(string id, decimal total, string currency = "USD") => new()
    {
        Id = id, InvoiceNumber = "#" + id, CustomerId = "CUS-001", Total = total, Balance = total,
        TotalUSD = currency == "USD" ? total : total * 1.25m, Status = InvoiceStatus.Sent, OriginalCurrency = currency,
        IssueDate = new DateTime(2026, 11, 1), DueDate = new DateTime(2026, 12, 1)
    };

    private static PhoneOp Pay(string invoiceId, decimal amount, decimal? balance = null, List<string>? seen = null) =>
        ApplyKit.Op(PhoneOpKinds.PaymentRecord, new PaymentRecordData
        {
            InvoiceId = invoiceId, Date = new DateOnly(2026, 11, 25), Amount = amount, PaymentMethod = "BankTransfer", Reference = "E-transfer",
            InvoiceBalance = balance, SeenPaymentIds = seen
        });

    #endregion

    #region invoice.create and invoice.remind

    [Fact]
    public void InvoiceCreate_WithTheDefaultHandler_IsHeldWithItsCiphertext()
    {
        var data = ApplyKit.Company();
        var op = ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true));
        var item = ApplyKit.Item(9, op);

        var batch = ApplyKit.Apply(data, item);

        Assert.Empty(data.Invoices);
        var applied = Assert.Single(batch.Items);
        Assert.Equal(PhoneItemOutcome.Held, applied.Outcome);
        Assert.False(applied.CanAcknowledge);
        var held = Assert.Single(data.PhoneSync.Held);
        Assert.Equal(9, held.ServerId);
        Assert.Equal(item.Ciphertext, held.Ciphertext);
        Assert.Equal(op.OpId, held.OpId);
        Assert.Equal(PhoneOpCodes.UnsupportedKind, held.Reason);
        Assert.Equal(PhoneOpStatus.Held, Assert.Single(data.PhoneSync.RecentResults).Status);
    }

    [Fact]
    public void AnEditedSend_IsNamedByTheFirstOpItReplaces_SoTheWebsiteEmailsItOnce()
    {
        var first = ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true));
        var edited = ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true));
        edited.Replaces = ["", "op-first", "op-second"];

        var plain = ApplyKit.Apply(ApplyKit.Applier(ApplyKit.Company(), new BookingInvoiceHandler()), ApplyKit.Item(1, first));
        var again = ApplyKit.Apply(ApplyKit.Applier(ApplyKit.Company(), new BookingInvoiceHandler()), ApplyKit.Item(2, edited));

        Assert.Equal(first.OpId, Assert.Single(plain.Sends).EmailKey);
        Assert.Equal("op-first", Assert.Single(again.Sends).EmailKey);
    }

    [Fact]
    public void InvoiceCreate_WithSend_WaitsToBeSent_AndARetryOfTheSameOpSendsRatherThanBooksAgain()
    {
        var data = ApplyKit.Company();
        var handler = new BookingInvoiceHandler();
        var op = ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true));

        var batch = ApplyKit.Apply(ApplyKit.Applier(data, handler), ApplyKit.Item(1, op));

        var invoice = Assert.Single(data.Invoices);
        Assert.Equal(op.OpId, invoice.PhoneUid);
        var applied = Assert.Single(batch.Items);
        Assert.Equal(PhoneItemOutcome.AwaitingSend, applied.Outcome);
        Assert.False(applied.CanAcknowledge);
        Assert.True(batch.Changed);
        var send = Assert.Single(batch.Sends);
        Assert.Equal(invoice.Id, send.InvoiceId);
        Assert.False(send.Reminder);
        Assert.DoesNotContain(op.OpId, data.PhoneSync.AppliedOpIds);
        Assert.Equal(0, handler.Sent);

        // The run stopped before sending, so the next run finds the invoice in the books and sends it without making another.
        var applier = ApplyKit.Applier(data, handler);
        var again = ApplyKit.Apply(applier, ApplyKit.Item(1, op));
        Assert.Single(data.Invoices);
        Assert.Equal(PhoneItemOutcome.AwaitingSend, Assert.Single(again.Items).Outcome);

        applier.CompleteSend(again, Assert.Single(again.Sends), new PhoneOpResult { Status = PhoneOpStatus.Booked });
        Assert.Equal(PhoneItemOutcome.Booked, Assert.Single(again.Items).Outcome);
        Assert.Contains(op.OpId, data.PhoneSync.AppliedOpIds);
        var result = data.PhoneSync.RecentResults.Last();
        Assert.Equal(op.OpId, result.OpId);
        Assert.Equal(PhoneOpStatus.Booked, result.Status);
        Assert.Equal(PhoneRecordKinds.Invoice, result.RecordKind);
        Assert.Equal(invoice.Id, result.RecordId);
        Assert.Equal(invoice.InvoiceNumber, result.RecordLabel);
    }

    [Theory]
    [InlineData(PhoneOpCodes.PortalNotSetUp)]
    [InlineData(PhoneOpCodes.SendFailed)]
    public void InvoiceCreate_SavedButNotEmailed_IsBookedWithTheCode(string code)
    {
        var data = ApplyKit.Company();
        var applier = ApplyKit.Applier(data, new BookingInvoiceHandler());
        var batch = ApplyKit.Apply(applier, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true))));

        applier.CompleteSend(batch, batch.Sends.Single(), new PhoneOpResult { Status = PhoneOpStatus.Booked, Code = code });

        Assert.Equal(PhoneItemOutcome.Booked, batch.Items.Single().Outcome);
        Assert.Equal(code, data.PhoneSync.RecentResults.Last().Code);
        Assert.Empty(data.PhoneSync.Held);
        Assert.Single(data.Invoices);
    }

    [Fact]
    public void InvoiceCreate_WhoseSendThrows_IsStillBooked_WithSendFailed()
    {
        var data = ApplyKit.Company();
        var applier = ApplyKit.Applier(data, new BookingInvoiceHandler());
        var batch = ApplyKit.Apply(applier, ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: true))));

        applier.CompleteSend(batch, batch.Sends.Single(), null, new HttpRequestException("offline"));

        Assert.Equal(PhoneItemOutcome.Booked, batch.Items.Single().Outcome);
        Assert.Equal(PhoneOpCodes.SendFailed, data.PhoneSync.RecentResults.Last().Code);
        Assert.Single(data.Invoices);
    }

    [Fact]
    public void InvoiceCreate_ThatFailsPartWay_LeavesNothingBehind_AndIsHeld()
    {
        var data = ApplyKit.Company();
        var handler = new BookingInvoiceHandler { ThrowAfterAdding = true };

        var batch = ApplyKit.Apply(ApplyKit.Applier(data, handler), ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.InvoiceCreate, NewInvoice(send: false))));

        Assert.Empty(data.Invoices);
        Assert.Empty(data.Customers);
        Assert.Equal(new IdGenerator(ApplyKit.Company()).NextInvoiceId(), new IdGenerator(data).NextInvoiceId());
        Assert.Equal(PhoneItemOutcome.Held, batch.Items.Single().Outcome);
        Assert.Equal(PhoneOpCodes.Error, data.PhoneSync.Held.Single().Reason);
        Assert.Single(batch.Errors);
    }

    [Fact]
    public void InvoiceRemind_ForADeletedInvoice_IsNotFound()
    {
        var data = ApplyKit.Company();

        var batch = ApplyKit.Apply(ApplyKit.Applier(data, new BookingInvoiceHandler()),
            ApplyKit.Item(1, ApplyKit.Op(PhoneOpKinds.InvoiceRemind, new InvoiceRemindData { InvoiceId = "INV-404" })));

        Assert.Empty(batch.Sends);
        Assert.Equal(PhoneOpCodes.NotFound, Assert.Single(data.PhoneSync.RecentResults).Code);
    }

    private static InvoiceCreateData NewInvoice(bool send) => new()
    {
        NewCustomer = new PhoneNewCustomer { Name = "New Client", Email = "client@example.com" },
        IssueDate = new DateOnly(2026, 11, 28),
        DueDate = new DateOnly(2026, 12, 28),
        Lines = [new PhoneLine { Description = "Design work", Quantity = 1, UnitPrice = 300m }],
        Send = send
    };

    /// <summary>Books a bare invoice the way the real handler's result looks, and counts the sends asked of it.</summary>
    private sealed class BookingInvoiceHandler : IPhoneInvoiceHandler
    {
        public bool ThrowAfterAdding { get; init; }

        public int Sent { get; private set; }

        public PhoneOpResult Create(CompanyData data, PhoneOp op, InvoiceCreateData payload)
        {
            var ids = new IdGenerator(data);
            data.Customers.Add(new Core.Models.Entities.Customer { Id = ids.NextCustomerId(), Name = payload.NewCustomer!.Name });
            var invoice = new Invoice
            {
                Id = ids.NextInvoiceId(), InvoiceNumber = "INV-2026-0001", CustomerId = data.Customers[^1].Id, Total = 300m,
                Status = payload.Send ? InvoiceStatus.Pending : InvoiceStatus.Draft, PhoneUid = op.OpId
            };
            data.Invoices.Add(invoice);
            if (ThrowAfterAdding)
                throw new InvalidOperationException("The tax engine failed.");
            return new PhoneOpResult { OpId = op.OpId, Status = PhoneOpStatus.Booked, RecordKind = PhoneRecordKinds.Invoice, RecordId = invoice.Id };
        }

        public Task<PhoneOpResult> SendAsync(CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder, CancellationToken ct, string? sendKey = null,
            string? shownTo = null)
        {
            Sent++;
            return Task.FromResult(new PhoneOpResult { Status = PhoneOpStatus.Booked });
        }
    }

    #endregion
}

using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services.Sync;

/// <summary>Books invoices made on the phone as the invoice window makes them, and sends them as the window and the Invoices page do.</summary>
/// <param name="newSender">Makes the sender for one send, so the plan the company is on then decides whether the free plan's limit applies.</param>
public sealed class PhoneInvoiceHandler(
    Func<InvoiceSendService> newSender,
    SalesTaxRulesService? rules = null,
    ITelemetryManager? telemetry = null) : IPhoneInvoiceHandler
{
    private SalesTaxRulesService Rules => rules ?? SalesTaxRulesService.Shared;

    /// <summary>Makes the invoice and, for a customer the phone added, the customer, and adds them to the books without sending anything or marking the company changed.</summary>
    public PhoneOpResult Create(CompanyData data, PhoneOp op, InvoiceCreateData payload)
    {
        // The loop meets an op again when the computer stopped between booking it and telling the server, and it must not book a second invoice.
        if (!string.IsNullOrEmpty(op.OpId) && data.Invoices.FirstOrDefault(i => i.PhoneUid == op.OpId) is { } booked)
            return Booked(op.OpId, booked, $"Invoice {booked.InvoiceNumber} is in your books.");

        if (payload.Lines is not { Count: > 0 })
            return Rejected(op.OpId, PhoneOpCodes.Invalid, "Add at least one line to the invoice.");
        if (payload.IssueDate == default || payload.DueDate == default)
            return Rejected(op.OpId, PhoneOpCodes.Invalid, "The invoice needs an issue date and a due date.");

        var customer = string.IsNullOrWhiteSpace(payload.CustomerId) ? null : data.GetCustomer(payload.CustomerId.Trim());
        var asked = customer == null ? payload.NewCustomer : null;
        if (customer == null)
        {
            if (asked == null || string.IsNullOrWhiteSpace(asked.Name))
            {
                return string.IsNullOrWhiteSpace(payload.CustomerId)
                    ? Rejected(op.OpId, PhoneOpCodes.Invalid, "Choose a customer for the invoice.")
                    : Rejected(op.OpId, PhoneOpCodes.NotFound, "That customer is no longer in your books. Choose another one and try again.");
            }

            if (!string.IsNullOrWhiteSpace(asked.Email) && !DataValidator.IsValidEmail(asked.Email))
                return Rejected(op.OpId, PhoneOpCodes.Invalid, $"\"{asked.Email.Trim()}\" isn't an email address.");

            customer = SameCustomer(data, asked);
        }

        var lines = new List<LineItem>();
        for (var i = 0; i < payload.Lines.Count; i++)
        {
            if (payload.Lines[i] is not { } line)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, $"Line {i + 1} is empty.");

            Product? product = null;
            if (!string.IsNullOrWhiteSpace(line.ProductId))
            {
                product = data.GetProduct(line.ProductId.Trim());
                if (product == null)
                    return Rejected(op.OpId, PhoneOpCodes.NotFound, $"The product on line {i + 1} is no longer in your books. Choose another one and try again.");
            }

            var description = string.IsNullOrWhiteSpace(line.Description) ? product?.Name ?? string.Empty : line.Description.Trim();
            if (description.Length == 0)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, $"Line {i + 1} needs a description or a product.");
            if (line.Quantity <= 0)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, $"Line {i + 1} needs a quantity above zero.");
            if (line.UnitPrice < 0)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, $"The price on line {i + 1} can't be below zero.");

            lines.Add(new LineItem
            {
                ProductId = product?.Id,
                Description = description,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Unit = product?.UnitOfMeasure ?? string.Empty,
                UnitCode = product?.UnitCode
            });
        }

        var issueDate = payload.IssueDate.ToDateTime(TimeOnly.MinValue);
        var invoice = InvoiceSendService.BuildNew(data, Rules, new NewInvoiceRequest(
            customer?.Id, issueDate, payload.DueDate.ToDateTime(TimeOnly.MinValue), lines, payload.Notes));

        // Only sending books the sale, so these stop an invoice that is to be sent but leave a draft alone, as the invoice window does.
        if (payload.Send)
        {
            if (FiledPeriodLock.LockingFiling(data, issueDate) is { } filing)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, FiledDateMessage(data, filing, issueDate));
            if (invoice.Total <= 0)
                return Rejected(op.OpId, PhoneOpCodes.Invalid, "An invoice to send needs a total above zero.");
        }

        var ids = new IdGenerator(data);
        if (customer == null)
        {
            customer = NewCustomer(asked!, ids.NextCustomerId());
            data.Customers.Add(customer);
            _ = telemetry?.TrackFeatureAsync(FeatureName.CustomerCreated, "phone");
        }
        else if (asked != null)
        {
            FillBlanks(customer, asked);
        }

        invoice.CustomerId = customer.Id;
        invoice.Id = ids.NextInvoiceId(issueDate: invoice.IssueDate);
        invoice.InvoiceNumber = ids.NextInvoiceNumber();
        invoice.Series = ids.LastInvoiceSeries;
        invoice.Status = payload.Send ? InvoiceStatus.Pending : InvoiceStatus.Draft;
        invoice.PhoneUid = op.OpId;

        // Booking can't wait for the internet, so a rate the computer doesn't hold yet comes later through the conversion queue.
        InvoiceSendService.ApplyUsdTotal(data, invoice, UsdConversion.CachedRate(invoice.OriginalCurrency, invoice.IssueDate));
        InvoiceTotalsService.Recalculate(invoice, data.Payments);
        data.Invoices.Add(invoice);
        _ = telemetry?.TrackFeatureAsync(FeatureName.InvoiceCreated, "phone");

        return Booked(op.OpId, invoice, payload.Send
            ? $"Invoice {invoice.InvoiceNumber} is in your books."
            : $"Draft invoice {invoice.InvoiceNumber} is in your books.");
    }

    /// <summary>Emails an invoice through the portal, its first send while it has never gone out and else a reminder, leaving it in the books with the reason when the send fails; the caller saves and fills in the op's id.</summary>
    public async Task<PhoneOpResult> SendAsync(CompanyData data, string invoiceId, string? sendTo, string? message, bool reminder, CancellationToken ct,
        string? sendKey = null, string? shownTo = null)
    {
        var invoice = data.GetInvoice(invoiceId);
        if (invoice == null)
            return Rejected(string.Empty, PhoneOpCodes.NotFound, "That invoice is no longer in your books.");

        var label = invoice.InvoiceNumber;
        var firstSend = NeverSent(invoice);
        if (!firstSend && !reminder)
            return Booked(string.Empty, invoice, $"Invoice {label} was sent.");

        if (reminder && invoice.Status is InvoiceStatus.Cancelled or InvoiceStatus.WrittenOff)
            return Rejected(string.Empty, PhoneOpCodes.Invalid, $"Invoice {label} is {invoice.Status.ToDisplayText().ToLowerInvariant()}, so there is nothing to remind the customer about.", invoice);
        if (reminder && invoice.IsPaidInFull)
            return Rejected(string.Empty, PhoneOpCodes.AlreadyPaid, $"Invoice {label} is paid in full.", invoice);

        string NotSent(string reason) => firstSend
            ? $"Invoice {label} is saved but wasn't sent: {reason}"
            : $"The reminder for invoice {label} wasn't sent: {reason}";

        var sender = newSender();
        if (!sender.CanPublish)
        {
            return Booked(string.Empty, invoice, NotSent("set up online payments in Argo Books on your computer to email invoices from your phone."),
                PhoneOpCodes.PortalNotSetUp);
        }

        var customer = data.GetCustomer(invoice.CustomerId);
        if (customer == null)
            return Booked(string.Empty, invoice, NotSent("its customer is no longer in your books."), PhoneOpCodes.SendFailed);

        // The books' address wins over one the phone copied from older books, but an address the user typed over the one shown is their choice.
        var typed = sendTo?.Trim() ?? string.Empty;
        var changedOnPhone = shownTo != null && typed.Length > 0 && !string.Equals(typed, shownTo.Trim(), StringComparison.OrdinalIgnoreCase);
        var recipient = changedOnPhone || string.IsNullOrWhiteSpace(customer.Email) ? typed : customer.Email.Trim();
        if (recipient.Length == 0)
            return Booked(string.Empty, invoice, NotSent($"{customer.Name} has no email address. Add one and send it again."), PhoneOpCodes.SendFailed);
        if (!DataValidator.IsValidEmail(recipient))
            return Booked(string.Empty, invoice, NotSent($"\"{recipient}\" isn't an email address."), PhoneOpCodes.SendFailed);

        SendOutcome outcome;
        try
        {
            outcome = firstSend
                ? await FirstSendAsync(data, invoice, recipient, sender, ct, sendKey)
                : await RemindAsync(data, invoice, recipient, sender, ct, sendKey);
        }
        catch (Exception)
        {
            outcome = new SendOutcome(SomethingWentWrong);
        }
        label = invoice.InvoiceNumber;

        if (outcome.StillSending)
        {
            return new PhoneOpResult
            {
                Status = PhoneOpStatus.Held, Code = PhoneOpCodes.SendPending, RecordKind = PhoneRecordKinds.Invoice, RecordId = invoice.Id,
                RecordLabel = label, Message = $"The email for invoice {label} may still be on its way. Your computer checks on it the next time it opens this company, or when you choose Try again in Settings."
            };
        }

        if (outcome.Failure != null)
            return Booked(string.Empty, invoice, NotSent(outcome.Failure), PhoneOpCodes.SendFailed);

        // An address the customer had none of is the one to use next time too.
        if (string.IsNullOrWhiteSpace(customer.Email))
        {
            customer.Email = recipient;
            customer.UpdatedAt = DateTime.UtcNow;
        }

        if (outcome.EmailFailed)
        {
            return Booked(string.Empty, invoice,
                $"Invoice {label} is on your payment portal, but the email to {recipient} could not be sent. Send a reminder to try again.",
                PhoneOpCodes.SendFailed);
        }

        // The portal's email has no room for a note of the user's own, so the phone is told it went without one.
        var note = string.IsNullOrWhiteSpace(message) ? string.Empty : " Invoice emails can't carry a personal note, so yours wasn't included.";
        return Booked(string.Empty, invoice, firstSend
            ? $"Invoice {label} was sent to {recipient}.{note}"
            : $"Invoice {label} was sent to {recipient} again.{note}");
    }

    private const string SomethingWentWrong = "something went wrong while sending it. Try again in a moment.";

    /// <summary>How long a send waits for an answer the printed invoice has to carry before the invoice is issued offline.</summary>
    internal static TimeSpan AnswerBeforePrintingWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a send from the phone waits for ZATCA to clear a Saudi tax invoice; one not cleared by then waits in Argo instead of reaching the buyer.</summary>
    internal static TimeSpan ZatcaClearanceWait { get; set; } = TimeSpan.FromSeconds(20);

    private const string NotClearedYet = "ZATCA hasn't cleared it yet. Argo keeps sending it, and once ZATCA clears it you can send it to your customer.";

    /// <summary>Why a send didn't go, or null when it went, and whether the portal published the invoice without emailing it.</summary>
    private sealed record SendOutcome(string? Failure, bool EmailFailed = false, bool StillSending = false);

    /// <summary>Sends an invoice that has never gone out as the invoice window sends one.</summary>
    private static async Task<SendOutcome> FirstSendAsync(CompanyData data, Invoice invoice, string recipient, InvoiceSendService sender, CancellationToken ct,
        string? sendKey)
    {
        if (FiledPeriodLock.LockingFiling(data, invoice.IssueDate) is { } filing)
        {
            return new SendOutcome(string.Format(CultureInfo.InvariantCulture,
                "its date, {0:MMMM d, yyyy}, is in a sales tax return you've filed. Unlock the return on the Sales Tax page on your computer, then send it again.",
                invoice.IssueDate));
        }

        if (invoice.Total <= 0)
            return new SendOutcome("its total is zero.");

        // A send the website already emailed under this key is a repeat, which the free plan neither refuses nor counts.
        if (await sender.CheckSendLimitAsync(invoice, ct) is { Allowed: false } usage && !await WasEmailedAsync(sender, invoice, data, sendKey, ct))
        {
            return new SendOutcome(string.IsNullOrEmpty(usage.ErrorMessage)
                ? $"the free plan sends up to {InvoiceSendService.MonthlyLimitOf(usage)} invoices a month, and this month's are used. Upgrade to Premium to send more."
                : usage.ErrorMessage);
        }

        // Published with the status it goes out with, as the window publishes it; a payment already on it keeps its payment status on top.
        var status = invoice.Status;
        var statusBeforePayment = invoice.StatusBeforePayment;
        if (statusBeforePayment == null)
            invoice.Status = InvoiceStatus.Sent;
        else
            invoice.StatusBeforePayment = InvoiceStatus.Sent;

        if (invoice.EInvoice is { Country: EInvoiceCountry.SaudiArabia, Status: EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending, Zatca.Flow: ZatcaFlow.Clearance })
        {
            invoice.Status = status;
            invoice.StatusBeforePayment = statusBeforePayment;
            return new SendOutcome(NotClearedYet);
        }

        // An invoice that goes through e-invoicing is checked and numbered as the window does it, before the customer sees it.
        var eInvoice = EInvoiceIssuer.Begin(data, invoice);
        if (eInvoice is { Stopped: true })
        {
            invoice.Status = status;
            invoice.StatusBeforePayment = statusBeforePayment;
            eInvoice.KeepProblems();
            return new SendOutcome($"it can't go to {EInvoiceCountries.SystemName(eInvoice.Country)} yet. {eInvoice.Problems[0].Meaning} Open it in Argo Books on your computer to fix it.");
        }
        if (eInvoice is { NeedsAnswerBeforePrinting: true, Country: EInvoiceCountry.SaudiArabia })
        {
            // A tax invoice reaches the buyer only once ZATCA clears it, and from the phone there is no owner at hand to share one it hasn't.
            var answered = await eInvoice.TryAnswerBeforePrintingAsync(ZatcaClearanceWait, cancellationToken: ct);
            if (!answered || eInvoice.Record?.Status == EInvoiceStatus.Rejected)
            {
                eInvoice.Complete();
                invoice.Status = status;
                invoice.StatusBeforePayment = statusBeforePayment;
                return new SendOutcome(answered
                    ? $"ZATCA rejected it. {eInvoice.Record!.Problems.FirstOrDefault()?.Meaning} Open it in Argo Books on your computer to fix it and send it again."
                    : NotClearedYet);
            }
        }
        else if (eInvoice is { NeedsAnswerBeforePrinting: true })
        {
            await eInvoice.SendBeforePrintingAsync(AnswerBeforePrintingWait, cancellationToken: ct);
        }
        eInvoice?.Attach();

        PortalPublishResponse response;
        try
        {
            response = await sender.PublishAsync(invoice, data, InvoiceTemplateFactory.TemplateOf(invoice, data), recipient, ct, sendKey);
        }
        catch (Exception)
        {
            response = new PortalPublishResponse { Success = false, Message = SomethingWentWrong };
        }

        // An invoice the tax system already recorded keeps its number and stays issued even when the portal fails.
        var kept = !response.Success && eInvoice is { KeepsNumber: true };
        if (!response.Success && !kept)
        {
            eInvoice?.Abandon();
            invoice.Status = status;
            invoice.StatusBeforePayment = statusBeforePayment;
            return new SendOutcome(InvoiceSendService.FailureDetail(response),
                StillSending: response.ErrorCode == InvoiceSendService.EmailInProgress || (response.MayHavePublished && sendKey != null));
        }

        sender.RecordSent(invoice, recipient, emailFailed: kept || !response.EmailSent);
        eInvoice?.Complete();
        InvoiceTotalsService.RecalculateStatus(invoice);
        invoice.UpdatedAt = DateTime.UtcNow;
        InvoiceSendService.LinkInvoiceToRentals(invoice, data);
        InvoiceSendService.LinkInvoiceToRevenue(invoice, data);
        if (InvoiceSendService.ScheduleFollowing(invoice, data) is { } followed)
            RecurringInvoiceService.CopyFromSource(followed, invoice);
        InvoiceSendService.BookRevenue(invoice, data);
        // The count is in before the next send in the run reads it.
        if (!response.EmailRepeat && !kept)
            await sender.CountSendAsync(invoice);
        return new SendOutcome(null, EmailFailed: kept || !response.EmailSent);
    }

    private static async Task<bool> WasEmailedAsync(InvoiceSendService sender, Invoice invoice, CompanyData data, string? sendKey, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sendKey))
            return false;
        try
        {
            return await sender.WasEmailedAsync(invoice, data, sendKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Sends an invoice that went out before again, as the Invoices page resends one.</summary>
    private static async Task<SendOutcome> RemindAsync(CompanyData data, Invoice invoice, string recipient, InvoiceSendService sender, CancellationToken ct,
        string? sendKey)
    {
        var resend = await sender.RepublishAsync(invoice, data, InvoiceTemplateFactory.TemplateOf(invoice, data), recipient, ct, sendKey);
        if (resend.Failure != null)
            return new SendOutcome(resend.Failure, StillSending: resend.StillSending);

        InvoiceSendService.RecordResent(invoice, recipient);
        return new SendOutcome(null);
    }

    // A payment puts its own status on top and keeps the one before it, and only a first send notes "Sent", so an invoice the Invoices page resent before it was ever sent still gets its first send.
    private static bool NeverSent(Invoice invoice) =>
        (invoice.StatusBeforePayment ?? invoice.Status) is InvoiceStatus.Draft or InvoiceStatus.Pending
        && invoice.History.All(h => h.Action != "Sent");

    /// <summary>The customer the phone's new customer already is: one with the same name and the same email, so an invoice never goes to someone else's address.</summary>
    private static Customer? SameCustomer(CompanyData data, PhoneNewCustomer asked)
    {
        var email = asked.Email?.Trim() ?? string.Empty;
        var name = asked.Name.Trim();
        return data.Customers.FirstOrDefault(c => string.Equals(c.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)
                                                  && string.Equals(c.Email?.Trim() ?? string.Empty, email, StringComparison.OrdinalIgnoreCase));
    }

    private static Customer NewCustomer(PhoneNewCustomer asked, string id) => new()
    {
        Id = id,
        Name = asked.Name.Trim(),
        Email = asked.Email?.Trim() ?? string.Empty,
        Phone = asked.Phone?.Trim() ?? string.Empty,
        Address = new Address { Street = asked.Address?.Trim() ?? string.Empty },
        Status = EntityStatus.Active,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    /// <summary>Gives a customer the details the phone typed that the books don't have yet, leaving every detail already there as it is.</summary>
    private static void FillBlanks(Customer customer, PhoneNewCustomer asked)
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(customer.Email) && !string.IsNullOrWhiteSpace(asked.Email))
        {
            customer.Email = asked.Email.Trim();
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(customer.Phone) && !string.IsNullOrWhiteSpace(asked.Phone))
        {
            customer.Phone = asked.Phone.Trim();
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(customer.Address.ToString()) && !string.IsNullOrWhiteSpace(asked.Address))
        {
            customer.Address.Street = asked.Address.Trim();
            changed = true;
        }

        if (changed)
            customer.UpdatedAt = DateTime.UtcNow;
    }

    private static string FiledDateMessage(CompanyData data, SalesTaxFiling filing, DateTime date) =>
        string.Format(CultureInfo.InvariantCulture,
            "{0:MMMM d, yyyy} is in a sales tax return you've filed. Pick a date after {1:MMMM d, yyyy}, or unlock the return on the Sales Tax page on your computer.",
            date, FiledPeriodLock.LockedRunEnd(data, filing));

    private static PhoneOpResult Booked(string opId, Invoice invoice, string message, string? code = null) => new()
    {
        OpId = opId,
        Status = PhoneOpStatus.Booked,
        Code = code,
        Message = message,
        RecordKind = PhoneRecordKinds.Invoice,
        RecordId = invoice.Id,
        RecordLabel = invoice.InvoiceNumber,
        At = DateTime.UtcNow
    };

    private static PhoneOpResult Rejected(string opId, string code, string message, Invoice? invoice = null) => new()
    {
        OpId = opId,
        Status = PhoneOpStatus.Rejected,
        Code = code,
        Message = message,
        RecordKind = invoice == null ? null : PhoneRecordKinds.Invoice,
        RecordId = invoice?.Id,
        RecordLabel = invoice?.InvoiceNumber,
        At = DateTime.UtcNow
    };
}

using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Shared.Telemetry;

namespace ArgoBooks.Core.Services;

/// <summary>What a new invoice is made from; everything else comes from the company's defaults.</summary>
public sealed record NewInvoiceRequest(string? CustomerId, DateTime IssueDate, DateTime DueDate, IReadOnlyList<LineItem> Lines, string? Notes);

/// <summary>How sending an invoice again went: why it failed, or null when the customer has it, and whether this was its first publish.</summary>
public sealed record ResendResult(string? Failure, bool MarkedPublished, bool StillSending = false);

/// <summary>Builds invoices, sends them through the payment portal and books what a sent invoice brings with it, for the invoice window, the Invoices page and the phone.</summary>
public sealed class InvoiceSendService(
    IInvoicePortal? portal,
    IUsageLimitService? freePlanSends,
    ITelemetryManager? telemetry = null,
    Action<List<string>>? onPaymentMethods = null,
    Func<bool>? hasPremium = null)
{
    private const string PublishedAction = "Published to Portal";

    /// <summary>The portal's answer while an earlier try of the same keyed send is still emailing.</summary>
    public const string EmailInProgress = "EMAIL_IN_PROGRESS";

    /// <summary>Whether there is a portal to publish through and the company is registered with it.</summary>
    public bool CanPublish => portal is { IsConfigured: true };

    private IInvoicePortal Portal => portal ?? throw new InvalidOperationException("There is no payment portal to publish through.");

    #region Building

    /// <summary>A new invoice made as the invoice window makes one, each line's tax code chosen for the customer and product, in the company's default template and currency; it has no number yet and is not in the books.</summary>
    public static Invoice BuildNew(CompanyData data, SalesTaxRulesService rules, NewInvoiceRequest request)
    {
        var catalog = new TaxCodeCatalog(data, rules);
        var taxDate = request.IssueDate.Date;
        var template = InvoiceTemplateFactory.DefaultFor(data);

        var lines = request.Lines.Select(l => l.Clone()).ToList();
        var unsavedBeforeTax = InvoiceMath.Subtotal(lines);
        SupplyPlace? place = null;
        foreach (var line in lines)
        {
            var choice = TaxCodeChooser.ForSaleLine(data, rules, taxDate, request.CustomerId, line.ProductId, unsavedBeforeTax, line.UnitPrice);
            line.TaxCodeId = string.IsNullOrEmpty(choice.CodeId) ? null : choice.CodeId;
            place = choice.Place;
        }

        var hasCodes = InvoiceMath.HasTaxCodes(lines);
        var pricesIncludeTax = hasCodes && new TaxCodeChooser(data, catalog, rules).PricesIncludeTaxByDefault(request.CustomerId);
        var subtotal = InvoiceMath.Subtotal(lines);
        var taxableBase = InvoiceMath.TaxableBase(subtotal, 0m, 0m, 0m);
        var parts = hasCodes
            ? InvoiceMath.TaxParts(lines, 0m, 0m, 0m, id => catalog.Resolve(id, taxDate), pricesIncludeTax)
            : [];
        var tax = hasCodes ? TaxPartMath.Tax(parts) : 0m;

        return new Invoice
        {
            CustomerId = request.CustomerId ?? string.Empty,
            IssueDate = request.IssueDate,
            DueDate = request.DueDate,
            LineItems = lines,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? template?.DefaultNotes ?? string.Empty : request.Notes.Trim(),
            Subtotal = subtotal,
            TaxAmount = tax,
            TaxRate = hasCodes ? InvoiceMath.CodedTaxRate(taxableBase, tax, pricesIncludeTax) : 0m,
            TaxIsFixed = false,
            TaxParts = parts,
            PricesIncludeTax = pricesIncludeTax,
            SupplyPlace = hasCodes && place != null ? new SupplyPlace { Country = place.Country, Region = place.Region } : null,
            Total = InvoiceMath.Total(taxableBase, pricesIncludeTax ? 0m : tax, 0m),
            OriginalCurrency = CurrencyInfo.GetByCode(data.Settings.Localization.Currency ?? "USD").Code,
            TemplateId = template?.Id ?? string.Empty,
            PassProcessingFee = true,
            ShowCompanyAddress = template?.ShowCompanyAddress ?? true,
            ShowCompanyPhone = template?.ShowCompanyPhone ?? true,
            ShowDueDateProminent = template?.ShowDueDateProminent ?? true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    /// <summary>The invoice's USD total at its issue date's rate, fetched when it isn't held, or pending when there is none so the conversion queue prices it later (docs/Calculations.md Rule 4).</summary>
    public static async Task ApplyUsdTotalAsync(CompanyData data, Invoice invoice)
    {
        // What it owes before this save's payments are counted, which the queue converts if it waits.
        invoice.Balance = Math.Max(0, invoice.Total - invoice.AmountPaid);
        UsdConversion.Apply(data, invoice, await UsdConversion.FetchRateAsync(invoice.OriginalCurrency, invoice.IssueDate));
    }

    /// <inheritdoc cref="ApplyUsdTotalAsync"/>
    public static void ApplyUsdTotal(CompanyData data, Invoice invoice, decimal? rate)
    {
        invoice.Balance = Math.Max(0, invoice.Total - invoice.AmountPaid);
        UsdConversion.Apply(data, invoice, rate);
    }

    #endregion

    #region Sending

    /// <summary>Whether the free plan's monthly send limit lets one more invoice go, or null when the plan has no limit.</summary>
    public async Task<UsageCheckResult?> CheckSendLimitAsync(CancellationToken cancellationToken = default)
    {
        if (freePlanSends == null || hasPremium?.Invoke() == true)
            return null;
        // Each send reads the count afresh, so sends made moments ago are counted before the next one goes.
        freePlanSends.InvalidateCache();
        return await freePlanSends.CheckUsageAsync(cancellationToken);
    }

    /// <summary>The same check for one invoice, which a corrective document or credit note skips because it does not count.</summary>
    public Task<UsageCheckResult?> CheckSendLimitAsync(Invoice invoice, CancellationToken cancellationToken = default) =>
        EInvoicing.EInvoicingAccess.CountsTowardFreePlan(invoice) ? CheckSendLimitAsync(cancellationToken) : Task.FromResult<UsageCheckResult?>(null);

    /// <summary>The monthly limit to name once the free plan's sends are used up.</summary>
    public static int MonthlyLimitOf(UsageCheckResult usage) =>
        usage.MonthlyLimit > 0 ? usage.MonthlyLimit : FreePlanLimits.InvoiceMonthly;

    /// <summary>Publishes an invoice to the portal, which emails it to <paramref name="recipientEmail"/> or the customer; the first publish that works is noted in the invoice's history.</summary>
    public async Task<PortalPublishResponse> PublishAsync(
        Invoice invoice, CompanyData data, InvoiceTemplate? template, string? recipientEmail = null, CancellationToken cancellationToken = default,
        string? emailKey = null)
    {
        // The customer pays in the invoice's own currency, whatever the screens show.
        var response = await Portal.PublishInvoiceAsync(
            invoice, data, template, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), recipientEmail, cancellationToken, emailKey);
        if (response.Success)
        {
            MarkPublished(invoice);
            KeepPortalUrl(invoice, response);

            // The portal answers with the payment methods it offers now, so the app's own record follows any change made on the website.
            if (response.PaymentMethods != null)
                onPaymentMethods?.Invoke(response.PaymentMethods);
        }

        return response;
    }

    /// <summary>Whether the website already emailed the send <paramref name="emailKey"/> names; it publishes and sends nothing.</summary>
    public async Task<bool> WasEmailedAsync(Invoice invoice, CompanyData data, string emailKey, CancellationToken cancellationToken = default)
    {
        var response = await Portal.PublishInvoiceAsync(
            invoice, data, null, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), null, cancellationToken, emailKey, emailRepeatOnly: true);
        return response is { Success: true, EmailRepeat: true };
    }

    /// <summary>Why a publish failed, in the portal's own words when it gave any.</summary>
    public static string FailureDetail(PortalPublishResponse response) =>
        !string.IsNullOrEmpty(response.Message) ? response.Message : "The payment portal did not return a payment link.";

    /// <summary>Marks a published invoice sent and notes where it went.</summary>
    public void RecordSent(Invoice invoice, string? email, bool emailFailed)
    {
        invoice.Status = InvoiceStatus.Sent;
        _ = telemetry?.TrackFeatureAsync(FeatureName.InvoiceSent);
        invoice.History.Add(new InvoiceHistoryEntry
        {
            Action = "Sent",
            Details = emailFailed
                ? $"Invoice published to the portal, but the email to {email} could not be sent"
                : $"Invoice sent to {email}",
            Timestamp = DateTime.UtcNow
        });
    }

    /// <summary>Counts a send against the free plan's monthly limit without waiting for the server.</summary>
    public void CountSend() => _ = CountSendAsync();

    /// <summary>Counts the invoice's send, unless it is a corrective document or credit note, without waiting for the server.</summary>
    public void CountSend(Invoice invoice) => _ = CountSendAsync(invoice);

    /// <summary>Counts the invoice's send, unless it is a corrective document or credit note.</summary>
    public Task CountSendAsync(Invoice invoice) =>
        EInvoicing.EInvoicingAccess.CountsTowardFreePlan(invoice) ? CountSendAsync() : Task.CompletedTask;

    /// <summary>Counts a send against the free plan's monthly limit, unless the company has Premium by the time it is counted.</summary>
    public async Task CountSendAsync()
    {
        if (freePlanSends == null || hasPremium?.Invoke() == true)
            return;
        try
        {
            await freePlanSends.IncrementUsageAsync();
        }
        catch (Exception)
        {
            // The invoice has gone by now, so a count that fails must not make the send look failed.
        }
    }

    /// <summary>Publishes a sent invoice again so the portal emails it again; the free plan's limit is left alone, as the customer already had the invoice once.</summary>
    public async Task<ResendResult> RepublishAsync(
        Invoice invoice, CompanyData data, InvoiceTemplate template, string? recipientEmail = null, CancellationToken cancellationToken = default,
        string? emailKey = null)
    {
        var response = await Portal.PublishInvoiceAsync(
            invoice, data, template, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), recipientEmail, cancellationToken, emailKey);
        // With a key, an answer that never came is asked again under the same key, which can't email twice.
        if (response.ErrorCode == EmailInProgress || (!response.Success && response.MayHavePublished && emailKey != null))
            return new ResendResult(InvoiceSendService.FailureDetail(response), false, StillSending: true);

        string? failure = null;
        if (!response.Success)
            failure = string.IsNullOrEmpty(response.Message) ? "The payment portal rejected the request." : response.Message;
        else if (!response.EmailSent)
            failure = "The payment portal could not send the email. Please try again.";

        // A resend can be an invoice's first publish, and only an invoice marked published has its payments pushed to the portal.
        var markedPublished = response.Success && MarkPublished(invoice);
        if (response.Success)
            KeepPortalUrl(invoice, response);

        return new ResendResult(failure, markedPublished);
    }

    /// <summary>Notes in the invoice's history that it went to the customer again.</summary>
    public static void RecordResent(Invoice invoice, string email) =>
        invoice.History.Add(new InvoiceHistoryEntry
        {
            Action = "Resent",
            Details = $"Invoice re-sent to {email}",
            Timestamp = DateTime.UtcNow
        });

    private static void KeepPortalUrl(Invoice invoice, PortalPublishResponse response)
    {
        if (!string.IsNullOrWhiteSpace(response.InvoiceUrl))
            invoice.PortalUrl = response.InvoiceUrl;
    }

    /// <summary>Notes an invoice's first publish in its history, and says whether this was it.</summary>
    private static bool MarkPublished(Invoice invoice)
    {
        if (invoice.History.Any(h => h.Action == PublishedAction))
            return false;

        invoice.History.Add(new InvoiceHistoryEntry
        {
            Action = PublishedAction,
            Details = "Invoice published to online payment portal",
            Timestamp = DateTime.UtcNow
        });
        return true;
    }

    #endregion

    #region Booking

    /// <summary>Links an invoice to any rental records referenced by its line items.</summary>
    public static void LinkInvoiceToRentals(Invoice invoice, CompanyData data)
    {
        foreach (var rentalId in invoice.LineItems
                     .Where(li => !string.IsNullOrEmpty(li.RentalRecordId))
                     .Select(li => li.RentalRecordId!)
                     .Distinct())
        {
            var rental = data.Rentals.FirstOrDefault(r => r.Id == rentalId);
            if (rental != null && !rental.InvoiceIds.Contains(invoice.Id))
                rental.InvoiceIds.Add(invoice.Id);
        }
    }

    /// <summary>Unlinks an invoice from any rental records referenced by its line items.</summary>
    public static void UnlinkInvoiceFromRentals(Invoice invoice, CompanyData data)
    {
        foreach (var rentalId in invoice.LineItems
                     .Where(li => !string.IsNullOrEmpty(li.RentalRecordId))
                     .Select(li => li.RentalRecordId!)
                     .Distinct())
        {
            var rental = data.Rentals.FirstOrDefault(r => r.Id == rentalId);
            rental?.InvoiceIds.Remove(invoice.Id);
        }
    }

    /// <summary>Links an invoice to any revenue records referenced by its line items.</summary>
    public static void LinkInvoiceToRevenue(Invoice invoice, CompanyData data)
    {
        foreach (var revenueId in invoice.LineItems
                     .Where(li => !string.IsNullOrEmpty(li.RevenueRecordId))
                     .Select(li => li.RevenueRecordId!)
                     .Distinct())
        {
            var revenue = data.Revenues.FirstOrDefault(r => r.Id == revenueId);
            if (revenue != null)
                revenue.InvoiceId = invoice.Id;
        }
    }

    /// <summary>The schedule set up from <paramref name="draft"/>, which follows it while it is a draft; the drafts the schedule makes are not its source, so editing one leaves it alone.</summary>
    public static RecurringInvoice? ScheduleFollowing(Invoice draft, CompanyData data) =>
        string.IsNullOrEmpty(draft.RecurringInvoiceId)
            ? null
            : data.RecurringInvoices.FirstOrDefault(s => s.Id == draft.RecurringInvoiceId && s.SourceInvoiceId == draft.Id);

    /// <summary>Books a sent invoice's revenue, unless a revenue the user recorded first is already linked to it.</summary>
    public static void BookRevenue(Invoice invoice, CompanyData data)
    {
        if (!data.Revenues.Any(r => r.InvoiceId == invoice.Id && !r.IsKeptDeposit))
            CreateRevenueFromInvoice(invoice, data);
    }

    /// <summary>Creates the revenue a sent invoice earns, so the revenue table stays the one source for every financial figure.</summary>
    public static void CreateRevenueFromInvoice(Invoice invoice, CompanyData data)
    {
        var revenueId = new IdGenerator(data).NextRevenueId(invoice.IssueDate);

        var description = invoice.LineItems.Count switch
        {
            0 => $"Invoice {invoice.InvoiceNumber}",
            1 => invoice.LineItems[0].Description,
            _ => $"{invoice.LineItems[0].Description} (+{invoice.LineItems.Count - 1} more)"
        };

        var totalQuantity = invoice.LineItems.Sum(li => li.Quantity);
        if (totalQuantity == 0) totalQuantity = 1;

        var feeAmount = InvoiceMath.CustomFee(invoice.Subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
        var discountAmount = InvoiceMath.Discount(invoice.Subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);

        // The deposit is held for the customer and TCS for the government, so neither is revenue (docs/Calculations.md §4); a deposit kept when the rental comes back is added then.
        var total = invoice.Total - invoice.SecurityDeposit - India.SalesTcs.On(invoice);

        var revenue = new Revenue
        {
            Id = revenueId,
            Date = invoice.IssueDate,
            CustomerId = invoice.CustomerId,
            Description = description,
            LineItems = invoice.LineItems.Select(li => new LineItem
            {
                ProductId = li.ProductId,
                Description = li.Description,
                Quantity = li.Quantity,
                UnitPrice = li.UnitPrice,
                TaxRate = li.TaxRate,
                TaxCodeId = li.TaxCodeId,
                Discount = li.Discount
            }).ToList(),
            // The revenue reports the invoice's tax, so it carries the parts the invoice charged.
            TaxCodeId = invoice.LineItems.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null),
            TaxParts = [.. invoice.TaxParts.Select(p => p.Clone())],
            PricesIncludeTax = invoice.PricesIncludeTax,
            SupplyPlace = invoice.SupplyPlace == null ? null : new SupplyPlace { Country = invoice.SupplyPlace.Country, Region = invoice.SupplyPlace.Region },
            Quantity = totalQuantity,
            UnitPrice = totalQuantity > 0 ? Math.Round(invoice.Subtotal / totalQuantity, 2, MidpointRounding.AwayFromZero) : 0,
            Subtotal = invoice.Subtotal,
            Amount = invoice.Subtotal,
            TaxRate = invoice.TaxRate,
            TaxAmount = invoice.TaxAmount,
            Fee = feeAmount + invoice.ShippingAmount,
            Discount = discountAmount,
            Total = total,
            PaymentMethod = PaymentMethod.Other,
            PaymentStatus = RevenuePaymentStatus.Unpaid,
            Notes = $"Auto-created from invoice {invoice.InvoiceNumber}",
            InvoiceId = invoice.Id,
            ReferenceNumber = invoice.InvoiceNumber,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            OriginalCurrency = invoice.OriginalCurrency
        };

        // At the invoice's rate. An invoice still waiting for its rate hands the wait on to its revenue, which the queue then converts from the same amounts.
        UsdConversion.Apply(data, revenue, UsdConversion.InvoiceRate(invoice));
        data.Revenues.Add(revenue);
    }

    #endregion
}

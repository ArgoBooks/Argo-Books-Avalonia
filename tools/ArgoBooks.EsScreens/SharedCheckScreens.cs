using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;

namespace ArgoBooks.EsScreens;

/// <summary>A German company's e-invoicing windows, which show that the Spain build's changes to the shared windows only change their look. Drawn only when named.</summary>
internal static class SharedCheckScreens
{
    public const string Prefix = "99-check";

    private static readonly DateTime Sent = new(2026, 12, 14, 9, 30, 0);

    public static void Register(ScreenList list)
    {
        list.Add($"{Prefix}-germany-rejected", "A German XRechnung the provider refused, in the details window", context =>
        {
            var invoice = German(context, EInvoiceStatus.Rejected);
            invoice.EInvoice!.Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem, Code = "BR-DE-15",
                    SystemText = "[BR-DE-15] Das Element \"Buyer reference\" (BT-10) muss übermittelt werden. Für Rechnungen an öffentliche Auftraggeber ist dies die Leitweg-ID des Empfängers.",
                    Meaning = "The customer's Leitweg-ID is missing.",
                    WhatToDo = ["Open the customer and type their Leitweg-ID under E-invoicing.", "Send the invoice again from here."]
                }
            ];
            context.Shell.EInvoiceDetailsModalViewModel.Open(context.Data, invoice);
        });
        list.Add($"{Prefix}-germany-correction", "Correcting a German XRechnung, with a lower price and a problem to fix", async context =>
        {
            var invoice = German(context, EInvoiceStatus.Accepted);
            var window = context.Shell.EInvoiceCorrectionModalViewModel;
            window.Open(context.Data, invoice, CorrectionKind.CreditPart);
            window.Rows[0].PriceText = "1000.00";
            window.ReasonText = "Preisnachlass von 100 € wie vereinbart.";
            await context.WaitAsync(300);
            window.Problems.Add(new EInvoiceProblemRow
            {
                Meaning = "The customer's Leitweg-ID is missing.", Code = "BR-DE-15",
                SystemText = "[BR-DE-15] Das Element \"Buyer reference\" (BT-10) muss übermittelt werden.",
                WhatToDo = ["Open the customer and type their Leitweg-ID under E-invoicing."]
            });
            window.HasProblems = true;
        });
    }

    // The designer's books with the company moved to Germany, so the windows take their German paths; the next screen loads the business again.
    private static Invoice German(ScreenContext context, EInvoiceStatus status)
    {
        context.Use(SpanishBusiness.Designer);
        context.Forget();
        var data = context.Data;
        data.Settings.Company.Country = "Germany";
        data.Settings.Company.Name = "Lindner Gestaltung GmbH";
        context.ShowAppPage("Invoices");
        var invoice = data.Invoices.Single(i => i.InvoiceNumber == SampleSpain.ToCorrect);
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Germany, Format = EInvoiceFormat.XRechnungUbl, Route = EInvoiceRouteKind.Provider, Status = status,
            IssuedAt = Sent, SentAt = Sent, DecidedAt = Sent.AddMinutes(4), FileName = $"{invoice.InvoiceNumber}.xml", FileCount = 1
        };
        invoice.EInvoice.Log(Sent, "Sent through Peppol", EInvoiceHistoryState.Done);
        return invoice;
    }
}

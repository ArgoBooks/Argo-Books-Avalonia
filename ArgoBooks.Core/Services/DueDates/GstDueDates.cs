using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>The GST returns and payments of an Indian business with a GST registration, from the returns India's sales tax rules file lists, such as GSTR-1, GSTR-3B, PMT-06 and GSTR-9.</summary>
public sealed class GstDueDates(SalesTaxRulesService? rules = null, GstReturnBooks? books = null) : IDueDateProvider
{
    public const string AgencyId = GstReturnList.AgencyId;

    public string Id => "gst";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => IndiaCompany.Is(data) ? [DueDateKind.Gst] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if (query.Kind is { } kind && kind != DueDateKind.Gst)
            yield break;

        var data = query.Data;
        var service = rules ?? SalesTaxRulesService.Shared;
        DateTime today = query.Today.Date;
        var shared = (books ?? GstReturnBooks.Shared).Remembering();
        var work = shared.Work();

        foreach (var reg in GstReturnList.RegistrationsOf(data))
        {
            // The same span the GST Returns page lists: from the first sale or purchase, or the registration's start, no more than two years back.
            DateTime from = GstReturnList.StartOf(data, reg, today);
            if (from < today.AddYears(-2)) from = today.AddYears(-2);
            var turnovers = work.TurnoversOf(data, reg, service, today);
            foreach (ScheduledReturn ret in GstSchemes.EndingBetween(data, reg, from, query.Until, service, turnovers.ForFloor))
            {
                if (ret.Rule.Kind == ReturnRule.KindStatement || ret.PeriodStart > today || GstReturnList.FiledAtAnotherFrequency(data, reg, ret))
                {
                    continue;
                }

                if (Item(data, GstSchemes.For(reg, ret), ret, today, service, shared) is { } item)
                {
                    yield return item;
                }
            }
        }
    }

    private static DueDateItem? Item(CompanyData data, TaxRegistration reg, ScheduledReturn ret, DateTime today, SalesTaxRulesService service, GstReturnBooks books)
    {
        GstFiledReturn? filed = GstFilings.Find(data, reg, ret);
        var payment = GstFilings.PaymentFor(data, reg, ret, filed);
        DateTime? doneOn = filed?.FiledOn.Date ?? payment?.PaidDate.Date;
        if (doneOn != null && ret.Due < today)
        {
            return null;
        }

        bool ended = ret.PeriodEnd < today;
        bool paysTax = GstFilings.PaysTax(ret.Rule.Id) || ret.Rule.Kind == ReturnRule.KindPayment;
        GstReturnFigures? figures = doneOn == null && ended ? books.For(new GstReturnQuery(data, reg, ret, service)) : null;

        // An optional return whose day has passed or that has nothing in it, or a payment with nothing to pay, isn't a date to keep.
        if (doneOn == null && ((ret.Rule.Optional && ret.Due < today) || ((ret.Rule.Optional || ret.Rule.Kind == ReturnRule.KindPayment) && figures?.IsNil == true)))
        {
            return null;
        }

        bool ready = ended && figures?.Problems.Count is null or 0;
        decimal? amount = !paysTax ? null : doneOn != null ? filed?.Amount ?? payment?.Amount : ready ? figures?.Amount : null;
        return new DueDateItem
        {
            Id = $"gst:{ret.Rule.Id.Replace("-", "", StringComparison.Ordinal)}:{reg.Id}:{ret.PeriodStart:yyyy-MM}",
            Date = ret.Due,
            ExtendedFrom = ret.Extended ? ret.RulesDue : null,
            Kind = DueDateKind.Gst,
            What = WhatOf(ret.Rule),
            For = ret.Rule.Due.Frequency switch
            {
                SalesTaxFrequency.Yearly => DueText.FinancialYear(ret.PeriodStart),
                SalesTaxFrequency.Quarterly => DueText.Quarter(ret.PeriodStart),
                _ => DueText.Month(ret.PeriodStart)
            },
            Amount = amount > 0 ? amount : null,
            Task = ret.Rule.Kind == ReturnRule.KindPayment ? DueDateTask.Pay : DueDateTask.File,
            IsReady = ready,
            DoneOn = doneOn
        };
    }

    private static DueText WhatOf(ReturnRule rule) => rule.Id switch
    {
        "gstr-1" => new DueText("GSTR-1"),
        "iff" => new DueText("IFF: invoices to businesses (optional)"),
        "gstr-3b" => new DueText("GSTR-3B and GST payment"),
        "pmt-06" => new DueText("PMT-06: monthly GST payment"),
        "cmp-08" => new DueText("CMP-08: quarterly GST payment"),
        "gstr-4" => new DueText("GSTR-4: annual return"),
        "gstr-9" => new DueText("GSTR-9: annual return"),
        "gstr-9c" => new DueText("GSTR-9C: reconciliation statement"),
        _ => DueText.Name(rule.Name)
    };
}

using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>TCS dates: each month's deposit, on a row of its own since its challan is separate from TDS, and each quarter's Form 143 and Form 133.</summary>
public sealed class SalesTcsDueDates : IDueDateProvider
{
    public string Id => "tcs";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => IndiaCompany.Is(data) ? [DueDateKind.Tds] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        var data = query.Data;
        if (!IndiaCompany.Is(data))
            yield break;

        foreach (var month in SalesTcsBook.DepositMonths(data, query.Today))
        {
            if (month.Due is not { } due || month.Tds <= 0 || due > query.Until)
                continue;
            yield return new DueDateItem
            {
                Id = $"tcs:deposit:{month.Month:yyyy-MM}",
                Date = due,
                Kind = DueDateKind.Tds,
                What = Tr("TCS deposit: sales"),
                For = DueText.Month(month.Month),
                Amount = month.Tds,
                Task = DueDateTask.Pay,
                IsReady = month.Month.AddMonths(1) <= query.Today,
                DoneOn = month.IsPaid ? month.PaidOn : null,
                Opens = SupplierTdsDueDates.Opens
            };
        }

        var years = SalesTcsBook.Sales(data).Select(i => SupplierTdsBook.QuarterOf(i.IssueDate).TaxYear).Distinct().Order();
        foreach (var year in years)
        {
            var certificates = SalesTcsBook.Certificates(data, year, query.Today);
            foreach (var quarter in SalesTcsBook.Returns(data, year, query.Today).Where(r => r.Lines > 0 && r.Due <= query.Until))
            {
                yield return new DueDateItem
                {
                    Id = $"tcs:form143:{year}-Q{(int)quarter.Quarter}",
                    Date = quarter.Due,
                    Kind = DueDateKind.Tds,
                    What = Tr("Form 143 (was 27EQ): TCS on sales"),
                    For = DueText.Quarter(quarter.Start),
                    Task = DueDateTask.File,
                    IsReady = quarter.State == TdsReturnState.Ready,
                    DoneOn = quarter.Filed?.FiledOn,
                    Opens = SupplierTdsDueDates.Opens
                };

                var sent = certificates.Where(c => c.Quarter == quarter.Quarter).ToList();
                var certificatesDue = IndiaTcs.Form133Due(quarter.Start);
                if (sent.Count == 0 || certificatesDue > query.Until)
                    continue;
                yield return new DueDateItem
                {
                    Id = $"tcs:form133:{year}-Q{(int)quarter.Quarter}",
                    Date = certificatesDue,
                    Kind = DueDateKind.Tds,
                    What = Tr("Form 133: TCS certificates to buyers"),
                    For = DueText.Quarter(quarter.Start),
                    Task = DueDateTask.File,
                    IsReady = sent.All(c => c.State != TdsCertificateState.NotReady),
                    DoneOn = sent.All(c => c.State == TdsCertificateState.Sent) ? sent.Max(c => c.SentOn) : null,
                    Opens = SupplierTdsDueDates.Opens
                };
            }
        }
    }

    private static DueText Tr(string english, params object[] args) => new(english, args);
}

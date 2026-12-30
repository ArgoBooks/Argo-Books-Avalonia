using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>Supplier TDS dates: each month's deposit beside that month's salary TDS, each Form 141, and each quarter's Form 140 and Form 131.</summary>
public sealed class SupplierTdsDueDates : IDueDateProvider
{
    /// <summary>The name the TDS window registers to open from a row.</summary>
    public const string Opens = "india-tds";

    public string Id => "tds";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => IndiaCompany.Is(data) ? [DueDateKind.Tds] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        var data = query.Data;
        if (!IndiaCompany.Is(data))
            yield break;

        foreach (var month in SupplierTdsBook.DepositMonths(data, query.Today))
        {
            if (month.Due is not { } due || month.Tds <= 0 || due > query.Until)
                continue;

            var item = new DueDateItem
            {
                Id = $"tds:deposit:{month.Month:yyyy-MM}",
                Date = due,
                Kind = DueDateKind.Tds,
                What = Tr("TDS deposit: supplier payments"),
                For = DueText.Month(month.Month),
                Amount = month.Tds,
                Task = DueDateTask.Pay,
                IsReady = month.Month.AddMonths(1) <= query.Today,
                DoneOn = month.IsPaid ? month.PaidOn : null,
                Opens = Opens,
                SharedRow = Deposit(month.Month)
            };
            if (month.IsForm141)
            {
                var supplier = data.GetSupplier(month.Form141Supplier!)?.Name ?? "";
                item = item with { Id = $"tds:form141:{month.Month:yyyy-MM}:{month.Form141Supplier}", What = Tr("Form 141: TDS on {0}", supplier), SharedRow = null };
            }
            yield return item;
        }

        var years = SupplierTdsBook.Bills(data).Select(b => SupplierTdsBook.QuarterOf(b.Date).TaxYear).Distinct().Order();
        foreach (var year in years)
        {
            var certificates = SupplierTdsBook.Certificates(data, year, query.Today);
            foreach (var quarter in SupplierTdsBook.Returns(data, year, query.Today).Where(r => r.Lines > 0 && r.Due <= query.Until))
            {
                yield return new DueDateItem
                {
                    Id = $"tds:form140:{year}-Q{(int)quarter.Quarter}",
                    Date = quarter.Due,
                    Kind = DueDateKind.Tds,
                    What = Tr("Form 140 (was 26Q): TDS on supplier payments"),
                    For = DueText.Quarter(quarter.Start),
                    Task = DueDateTask.File,
                    IsReady = quarter.State == TdsReturnState.Ready,
                    DoneOn = quarter.Filed?.FiledOn,
                    Opens = Opens
                };

                var sent = certificates.Where(c => c.Quarter == quarter.Quarter).ToList();
                var certificatesDue = IndiaTds.Form131Due(quarter.Start);
                if (sent.Count == 0 || certificatesDue > query.Until)
                    continue;
                yield return new DueDateItem
                {
                    Id = $"tds:form131:{year}-Q{(int)quarter.Quarter}",
                    Date = certificatesDue,
                    Kind = DueDateKind.Tds,
                    What = Tr("Form 131: TDS certificates to suppliers"),
                    For = DueText.Quarter(quarter.Start),
                    Task = DueDateTask.File,
                    IsReady = sent.All(c => c.State != TdsCertificateState.NotReady),
                    DoneOn = sent.All(c => c.State == TdsCertificateState.Sent) ? sent.Max(c => c.SentOn) : null,
                    Opens = Opens
                };
            }
        }
    }

    /// <summary>The row a month's salary and supplier TDS deposits share.</summary>
    public static SharedDueRow Deposit(DateTime month) =>
        new($"tds-deposit:{month:yyyy-MM}", Tr("TDS deposit: salaries and supplier payments"));

    private static DueText Tr(string english, params object[] args) => new(english, args);
}

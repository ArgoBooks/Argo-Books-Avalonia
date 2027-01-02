using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A voided invoice or expense in the void report.</summary>
public sealed record BirVoidRow(string When, string Record, string Party, string Amount, string By, string Reason);

/// <summary>One customer's quarter in the BIR Form 2307 matching: the tax withheld in the books, what its 2307 says, and whether they agree.</summary>
public sealed class Bir2307Row(string customer, string quarter, string atc, string books, string certified, string status, Bir2307Status kind, string action, IRelayCommand command)
{
    public string Customer { get; } = customer;
    public string Quarter { get; } = quarter;
    public string Atc { get; } = atc;
    public string Books { get; } = books;
    public string Certified { get; } = certified;
    public string Status { get; } = status;
    public bool IsMatched => kind == Bir2307Status.Matched;
    public bool IsMissing => kind == Bir2307Status.Missing;
    public bool IsDifferent => kind == Bir2307Status.Different;
    public string ActionText { get; } = action;
    public IRelayCommand Command { get; } = command;
}

/// <summary>A customer to pick on a BIR Form 2307.</summary>
public sealed record BirCustomerChoice(string Id, string Name)
{
    public override string ToString() => Name;
}

public partial class BirCasModalViewModel
{
    private int _reportYear;
    private Bir2307? _editingCertificate;

    private static string QuarterName(int year, int quarter) => $"{DueText.Quarter(new DateTime(year, quarter * 3 - 2, 1)).English.Translate()} {year}";

    private static string CustomerName(CompanyData data, string customerId) =>
        data.GetCustomer(customerId) is { } customer ? customer.CompanyName is { Length: > 0 } company ? company : customer.Name : customerId;

    #region Void report

    public ObservableCollection<BirVoidRow> VoidRows { get; } = [];

    [ObservableProperty]
    private bool _isVoidReportOpen;

    [ObservableProperty]
    private string _voidReportTitle = string.Empty;

    private BirReportRow VoidReport(CompanyData data, int year)
    {
        _reportYear = year;
        var voids = BirVoids.Between(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31));
        VoidReportTitle = "Void report, {0}: every record voided, with who voided it, when and why".TranslateFormat(year);
        VoidRows.Clear();
        foreach (BirVoid entry in voids)
        {
            VoidRows.Add(new BirVoidRow(entry.VoidedAt.ToLocalTime().ToString("d MMM yyyy, h:mm tt", CultureInfo.InvariantCulture), BirVoids.Title(entry),
                entry.Party, Money(entry.Amount), entry.VoidedBy, entry.Reason));
        }

        return new BirReportRow("Void report, {0}".TranslateFormat(year), string.Empty,
            voids.Count == 0
                ? "Nothing was voided in {0}.".TranslateFormat(year)
                : "Voided: {0}. Each keeps who voided it, when and why, and stays out of your totals and books.".TranslateFormat(string.Join(", ", voids.Select(v => v.Number))),
            false, voids.Count == 0 ? null : IsVoidReportOpen ? "Hide the list".Translate() : "See the list".Translate(), voids.Count == 0 ? null : ToggleVoidReportCommand);
    }

    [RelayCommand]
    private void ToggleVoidReport()
    {
        IsVoidReportOpen = !IsVoidReportOpen;
        Refresh();
    }

    [RelayCommand]
    private async Task PrintVoidReportAsync()
    {
        if (Data is not { } data)
            return;
        BirSheet sheet = BirVoids.Report(data, _reportYear);
        StatusMessage = await SgPayrollFiles.SavePdfAsync("Save the void report".Translate(), $"{sheet.FileName}.pdf",
            () => BirDocuments.Pdf(sheet, Header(data)), "Bir.VoidReport") ?? string.Empty;
    }

    #endregion

    #region BIR Form 2307

    public ObservableCollection<Bir2307Row> Certificates { get; } = [];

    [ObservableProperty]
    private bool _is2307Open;

    [ObservableProperty]
    private string _certificatesTitle = string.Empty;

    [ObservableProperty]
    private bool _hasNoCertificateRows;

    private BirReportRow WithholdingReport(CompanyData data, int year, decimal withheld, int count)
    {
        _reportYear = year;
        var matches = Bir2307Matching.For(data, year);
        FillCertificates(data, year, matches);
        int matched = matches.Count(m => m.Status == Bir2307Status.Matched);
        int missing = matches.Count(m => m.Status == Bir2307Status.Missing);
        int different = matches.Count(m => m.Status == Bir2307Status.Different);
        string detail = "{0} on {1} collections. BIR Form 2307: {2} matched, {3} missing, {4} different. Claim what the certificates show on your income tax return."
            .TranslateFormat(Money(withheld), count, matched, missing, different);
        return new BirReportRow("Tax your customers withheld, {0}".TranslateFormat(year), string.Empty, detail, false,
            Is2307Open ? "Hide the 2307s".Translate() : "Match the 2307s".Translate(), Toggle2307Command);
    }

    private void FillCertificates(CompanyData data, int year, IReadOnlyList<Bir2307Match> matches)
    {
        CertificatesTitle = "BIR Form 2307 from your customers, {0}: each quarter's certificate beside the tax withheld in your books".TranslateFormat(year);
        Certificates.Clear();
        foreach (Bir2307Match match in matches)
        {
            string atc = match.Certificates.Select(c => c.Atc).FirstOrDefault(a => a.Length > 0)
                         ?? data.Settings.Company.Philippines?.WithholdingCustomers.FirstOrDefault(w => w.CustomerId == match.CustomerId)?.Atc ?? string.Empty;
            string status = match.Status switch
            {
                Bir2307Status.Matched => "Matched".Translate(),
                Bir2307Status.Missing => "Missing".Translate(),
                _ => match.Difference > 0
                    ? "{0} more".TranslateFormat(Money(match.Difference))
                    : "{0} less".TranslateFormat(Money(-match.Difference)),
            };
            var row = match;
            Certificates.Add(new Bir2307Row(match.Customer, QuarterName(year, match.Quarter), atc, Money(match.Withheld),
                match.Certificates.Count == 0 ? "-" : Money(match.Certified), status, match.Status,
                match.Certificates.Count == 0 ? "Record".Translate() : "Edit".Translate(),
                new RelayCommand(() => OpenCertificate(row))));
        }

        HasNoCertificateRows = Certificates.Count == 0;
    }

    [RelayCommand]
    private void Toggle2307()
    {
        Is2307Open = !Is2307Open;
        if (!Is2307Open)
            IsCertificateFormOpen = false;
        Refresh();
    }

    #endregion

    #region Recording a 2307

    [ObservableProperty]
    private bool _isCertificateFormOpen;

    [ObservableProperty]
    private string _certificateFormTitle = string.Empty;

    public ObservableCollection<BirCustomerChoice> CertificateCustomers { get; } = [];

    [ObservableProperty]
    private BirCustomerChoice? _certificateCustomer;

    public ObservableCollection<string> CertificateQuarters { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Month1Label), nameof(Month2Label), nameof(Month3Label))]
    private int _certificateQuarterIndex;

    public IReadOnlyList<BirAtc> CertificateAtcs => BirAtcCodes.For(Data);

    [ObservableProperty]
    private BirAtc? _certificateAtc;

    [ObservableProperty]
    private string _month1Text = string.Empty;

    [ObservableProperty]
    private string _month2Text = string.Empty;

    [ObservableProperty]
    private string _month3Text = string.Empty;

    [ObservableProperty]
    private string _taxWithheldText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCertificateError))]
    private string _certificateError = string.Empty;

    public bool HasCertificateError => CertificateError.Length > 0;

    private string MonthLabel(int offset) => DueText.Month(new DateTime(_reportYear > 0 ? _reportYear : Today.Year, CertificateQuarterIndex * 3 + 1 + offset, 1)).English.Translate();

    public string Month1Label => MonthLabel(0);
    public string Month2Label => MonthLabel(1);
    public string Month3Label => MonthLabel(2);

    private static string Amount(decimal value) => value.ToString("#,##0.00", CultureInfo.InvariantCulture);

    [RelayCommand]
    private void NewCertificate()
    {
        if (Data is not { } data)
            return;
        var match = Bir2307Matching.For(data, _reportYear).FirstOrDefault(m => m.Status == Bir2307Status.Missing);
        if (match != null)
        {
            OpenCertificate(match);
            return;
        }

        PrepareCertificateForm(data);
        _editingCertificate = null;
        CertificateFormTitle = "Record a BIR Form 2307".Translate();
        CertificateCustomer = CertificateCustomers.FirstOrDefault();
        CertificateQuarterIndex = Math.Max(0, Bir2307Matching.QuarterOf(Today) - 2);
        CertificateAtc = null;
        Month1Text = Month2Text = Month3Text = TaxWithheldText = string.Empty;
        IsCertificateFormOpen = true;
    }

    private void OpenCertificate(Bir2307Match match)
    {
        if (Data is not { } data)
            return;
        PrepareCertificateForm(data);
        _editingCertificate = match.Certificates.FirstOrDefault();
        CertificateCustomer = CertificateCustomers.FirstOrDefault(c => c.Id == match.CustomerId);
        CertificateQuarterIndex = match.Quarter - 1;
        if (_editingCertificate is { } certificate)
        {
            CertificateFormTitle = "BIR Form 2307 from {0}, {1}".TranslateFormat(match.Customer, QuarterName(certificate.Year, certificate.Quarter));
            CertificateAtc = BirAtcCodes.Find(certificate.Atc);
            Month1Text = Amount(certificate.Month1);
            Month2Text = Amount(certificate.Month2);
            Month3Text = Amount(certificate.Month3);
            TaxWithheldText = Amount(certificate.TaxWithheld);
        }
        else
        {
            // The form starts from the books, so a certificate that agrees with them needs no typing.
            CertificateFormTitle = "Record the BIR Form 2307 from {0}, {1}".TranslateFormat(match.Customer, QuarterName(match.Year, match.Quarter));
            CertificateAtc = BirAtcCodes.Find(data.Settings.Company.Philippines?.WithholdingCustomers.FirstOrDefault(w => w.CustomerId == match.CustomerId)?.Atc);
            Month1Text = Amount(match.MonthlyIncome[0]);
            Month2Text = Amount(match.MonthlyIncome[1]);
            Month3Text = Amount(match.MonthlyIncome[2]);
            TaxWithheldText = Amount(match.Withheld);
        }

        Is2307Open = true;
        IsCertificateFormOpen = true;
    }

    private void PrepareCertificateForm(CompanyData data)
    {
        CertificateError = string.Empty;
        OnPropertyChanged(nameof(CertificateAtcs));
        CertificateCustomers.Clear();
        var withholding = data.Settings.Company.Philippines?.WithholdingCustomers.Select(w => w.CustomerId).ToHashSet() ?? [];
        foreach (var customer in data.Customers.OrderBy(c => !withholding.Contains(c.Id)).ThenBy(c => CustomerName(data, c.Id), StringComparer.CurrentCulture))
            CertificateCustomers.Add(new BirCustomerChoice(customer.Id, CustomerName(data, customer.Id)));
        CertificateQuarters.Clear();
        int year = _reportYear > 0 ? _reportYear : Today.Year;
        for (int quarter = 1; quarter <= 4; quarter++)
            CertificateQuarters.Add(QuarterName(year, quarter));
    }

    [RelayCommand]
    private void CancelCertificate()
    {
        IsCertificateFormOpen = false;
        _editingCertificate = null;
    }

    private static bool TryAmount(string text, out decimal value) =>
        decimal.TryParse(string.IsNullOrWhiteSpace(text) ? "0" : text.Replace("\u20b1", string.Empty, StringComparison.Ordinal).Trim(),
            NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0;

    [RelayCommand]
    private void SaveCertificate()
    {
        if (Data is not { } data)
            return;
        if (CertificateCustomer is not { } customer)
        {
            CertificateError = "Choose the customer that sent the certificate.".Translate();
            return;
        }

        if (CertificateAtc is not { } atc)
        {
            CertificateError = "Choose the tax code (ATC) the certificate shows.".Translate();
            return;
        }

        if (!TryAmount(Month1Text, out decimal month1) || !TryAmount(Month2Text, out decimal month2) || !TryAmount(Month3Text, out decimal month3)
            || !TryAmount(TaxWithheldText, out decimal tax))
        {
            CertificateError = "Type each amount as a number, such as 180,000.00.".Translate();
            return;
        }

        var ph = data.Settings.Company.Philippines ??= new CompanyPhilippines();
        var saved = new Bir2307
        {
            Id = _editingCertificate?.Id ?? Guid.NewGuid().ToString("N"), CustomerId = customer.Id, Year = _reportYear, Quarter = CertificateQuarterIndex + 1,
            Atc = atc.Code, Month1 = month1, Month2 = month2, Month3 = month3, TaxWithheld = tax
        };
        Bir2307? replaced = _editingCertificate;
        string name = $"BIR Form 2307 from {customer.Name}, Q{saved.Quarter} {saved.Year}";

        void Put(Bir2307? remove, Bir2307? add)
        {
            if (remove != null)
                ph.Certificates2307.Remove(remove);
            if (add != null && !ph.Certificates2307.Contains(add))
                ph.Certificates2307.Add(add);
            data.MarkAsModified();
            if (IsOpen)
                Refresh();
        }

        IsCertificateFormOpen = false;
        _editingCertificate = null;
        App.EventLogService?.SetPendingNote($"{Money(tax)} tax withheld on {Money(saved.IncomePayments)} of income payments, ATC {atc.Code}");
        Put(replaced, saved);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            $"{(replaced == null ? "Add" : "Edit")} certificate '{name}'",
            () => Put(saved, replaced),
            () => Put(replaced, saved)));
        StatusMessage = "Recorded the BIR Form 2307 from {0} for {1}.".TranslateFormat(customer.Name, QuarterName(saved.Year, saved.Quarter));
    }

    #endregion
}

using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One VERI*FACTU record in the list: the document, what kind of record it is, when it was made, its fingerprint and the AEAT's answer.</summary>
public sealed record VerifactuRecordRow(string Position, string Document, string Customer, string Kind, string MadeAt, string Total,
    string Huella, string Previous, string Status, IndiaTone Tone);

/// <summary>The window listing the company's VERI*FACTU records, newest first, with each one's fingerprint and the one it chains to.</summary>
public partial class VerifactuRecordsModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;

    public VerifactuRecordsModalViewModel() : this(() => App.CompanyManager?.CompanyData)
    {
    }

    public VerifactuRecordsModalViewModel(Func<CompanyData?> data) => _data = data;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = "";

    public ObservableCollection<VerifactuRecordRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    private bool _messageIsError;

    public bool HasMessage => Message.Length > 0;

    public void Open()
    {
        if (_data() is not { } data)
            return;
        var currency = data.Settings.Localization.Currency;
        var entries = VerifactuChain.Records(data).ToList();
        Subtitle = entries.Count == 0
            ? "No records yet.".Translate()
            : "{0} records since {1}. Each holds the fingerprint of the one before it, so none can be changed or taken out unnoticed."
                .TranslateFormat(entries.Count, DateFormatService.Format(MadeAt(entries[0].Link)));
        Rows.Clear();
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            var link = entry.Link;
            var (status, tone) = link.Status switch
            {
                VerifactuLinkStatus.AcceptedWithErrors => ("Accepted with errors".Translate(), IndiaTone.Info),
                VerifactuLinkStatus.Accepted => ("Accepted".Translate(), IndiaTone.Good),
                VerifactuLinkStatus.Rejected => ("Rejected".Translate(), IndiaTone.Danger),
                _ => ("Waiting to send".Translate(), IndiaTone.Info)
            };
            var kind = entry.IsCancellation ? "Cancellation".Translate()
                : entry.IsCorrection ? "Rectifying ({0})".TranslateFormat(link.InvoiceType ?? "R1")
                : "Invoice ({0})".TranslateFormat(link.InvoiceType ?? "F1");
            var made = MadeAt(link);
            Rows.Add(new VerifactuRecordRow((i + 1).ToString(CultureInfo.CurrentCulture), entry.Number,
                SpainCompany.PartyName(data.GetCustomer(entry.CustomerId)), kind,
                $"{DateFormatService.Format(made)} {made.ToString("HH:mm", CultureInfo.CurrentCulture)}",
                entry.IsCancellation ? "" : MoneyFormat.Format(entry.Total, currency, CurrencyInfo.GetByCode(currency).Symbol, 2),
                Verifactu.Short(link.Huella), link.PreviousHuella == null ? "First record".Translate() : Verifactu.Short(link.PreviousHuella),
                status, tone));
        }
        Message = "";
        IsOpen = true;
    }

    // The time shown is the one the record carries, Spain's time when it was made.
    private static DateTime MadeAt(VerifactuLink link) =>
        DateTimeOffset.TryParse(link.RecordTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time.DateTime : link.MadeAt;

    /// <summary>Works every fingerprint out again from its record and checks each one chains to the record before it.</summary>
    [RelayCommand]
    private void CheckChain()
    {
        if (_data() is not { } data)
            return;
        var unbroken = VerifactuChain.IsUnbroken(data);
        MessageIsError = !unbroken;
        Message = unbroken
            ? "The chain is whole: every fingerprint matches its record and the one before it.".Translate()
            : "A record doesn't match its fingerprint. Contact Argo Books support before you issue another invoice.".Translate();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;
}

/// <summary>One item of the declaración responsable, with its answer or a note that the producer still has to supply it.</summary>
public sealed record DeclarationRow(string Letter, string Text, string Answer, bool IsMissing)
{
    public bool HasAnswer => Answer.Length > 0;
}

/// <summary>The window showing Argo Books' declaración responsable for the version running, as article 13 of RD 1007/2023 asks.</summary>
public partial class VerifactuDeclarationModalViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = "";

    public string Heading => VerifactuDeclaration.Title;

    public ObservableCollection<DeclarationRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    public bool HasMessage => Message.Length > 0;

    public void Open()
    {
        Subtitle = "Argo Books {0}. The producer signs one for each version; it needs no registration with the AEAT.".TranslateFormat(AppInfo.VersionNumber);
        Rows.Clear();
        foreach (var item in VerifactuDeclaration.Items(AppInfo.VersionNumber))
        {
            var missing = item.Answer == null && item.Letter != "1.k)";
            Rows.Add(new DeclarationRow(item.Letter, item.Text, missing ? "Se completa al publicar la versión." : item.Answer ?? "", missing));
        }
        Message = "";
        IsOpen = true;
    }

    [RelayCommand]
    private async Task CopyText()
    {
        var text = VerifactuDeclaration.Title + Environment.NewLine + Environment.NewLine
                   + string.Join(Environment.NewLine, Rows.Select(r => $"{r.Letter} {r.Text} {r.Answer}".TrimEnd()));
        if (await App.CopyToClipboardAsync(text))
            Message = "Copied.".Translate();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;
}

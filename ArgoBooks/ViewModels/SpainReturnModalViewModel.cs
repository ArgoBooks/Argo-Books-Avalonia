using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The return window's converters: a top rule over a total line, and amounts set to the right.</summary>
public static class SpainReturnModalConverters
{
    public static readonly Avalonia.Data.Converters.IValueConverter TotalBorder =
        new Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Thickness>(total => total ? new Avalonia.Thickness(0, 1, 0, 0) : default);

    public static readonly Avalonia.Data.Converters.IValueConverter Alignment =
        new Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.TextAlignment>(amount => amount ? Avalonia.Media.TextAlignment.Right : Avalonia.Media.TextAlignment.Left);
}

/// <summary>One numbered box with its figure, which copies in the AEAT's own way of writing it when clicked.</summary>
public sealed class SpainBoxItem(SpainBox? box)
{
    public string Number => box?.Number ?? "";

    public string Value => box == null ? "" : box.Kind switch
    {
        SpainBoxKind.Percent => box.Value.ToString("0.##", CultureInfo.CurrentCulture) + " %",
        SpainBoxKind.Count => box.Value.ToString("0", CultureInfo.CurrentCulture),
        _ => box.Value.ToString("N2", CultureInfo.CurrentCulture)
    };

    /// <summary>The figure as the AEAT's forms take it: no thousands separator and a decimal comma.</summary>
    public string Copied => box == null ? "" : box.Kind == SpainBoxKind.Count
        ? box.Value.ToString("0", CultureInfo.InvariantCulture)
        : box.Value.ToString(box.Kind == SpainBoxKind.Percent ? "0.##" : "0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    public bool HasBox => box != null;
}

/// <summary>A document or sum behind a line, with a figure under each of the line's columns.</summary>
public sealed record SpainSourceItem(string Title, string? Detail, IReadOnlyList<string> Values)
{
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}

/// <summary>One line of a return: what it is in plain words, the AEAT's own wording, and its boxes.</summary>
public sealed partial class SpainLineItem : ObservableObject
{
    public SpainLineItem(SpainLine line, IReadOnlyList<SpainBoxItem> boxes)
    {
        Label = line.Label;
        FormWording = line.FormWording ?? "";
        Boxes = boxes;
        IsTotal = line.IsTotal;
        Sources = line.Sources.Select(s => new SpainSourceItem(s.Title, s.Detail,
            s.Values.Select(v => v is { } value ? value.ToString("N2", CultureInfo.CurrentCulture) : "").ToList())).ToList();
    }

    public string Label { get; }

    public string FormWording { get; }

    public bool HasFormWording => FormWording.Length > 0;

    public IReadOnlyList<SpainBoxItem> Boxes { get; }

    public bool IsTotal { get; }

    public IReadOnlyList<SpainSourceItem> Sources { get; }

    public bool HasSources => Sources.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClosed), nameof(ShowsOpen))]
    private bool _isExpanded;

    public bool ShowsClosed => HasSources && !IsExpanded;

    public bool ShowsOpen => HasSources && IsExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>A part of a return, headed the way the AEAT heads it.</summary>
public sealed record SpainCardItem(string Number, string Title, IReadOnlyList<string> Headings, IReadOnlyList<SpainLineItem> Lines, string? Note)
{
    public bool HasNumber => Number.Length > 0;

    public bool HasNote => !string.IsNullOrEmpty(Note);
}

/// <summary>A cell of a table of declared parties, with the width its column takes.</summary>
public sealed record SpainTableCellItem(string Text, double Width, bool IsAmount, bool IsHeading = false);

/// <summary>One declared party's row.</summary>
public sealed record SpainTableRowItem(IReadOnlyList<SpainTableCellItem> Cells);

/// <summary>The customers, suppliers or payees an informative return declares, one row each.</summary>
public sealed record SpainTableItem(string Title, IReadOnlyList<SpainTableCellItem> Headings, IReadOnlyList<SpainTableRowItem> Rows, string? Note)
{
    public bool HasRows => Rows.Count > 0;

    public bool HasNote => !string.IsNullOrEmpty(Note);
}

/// <summary>The window for one Spanish return: each part box by box with the records behind its lines, the result and how to file it in the Sede electrónica.</summary>
public partial class SpainReturnModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private SpainPeriod? _period;

    public SpainReturnModalViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today)
    {
    }

    public SpainReturnModalViewModel(Func<CompanyData?> data, Func<DateTime> today)
    {
        _data = data;
        _today = today;
    }

    public SpainReturnForm? Form { get; private set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    public ObservableCollection<SpainCardItem> Cards { get; } = [];

    public ObservableCollection<SpainTableItem> Tables { get; } = [];

    [ObservableProperty]
    private string _resultLabel = "";

    [ObservableProperty]
    private string _resultAmount = "";

    [ObservableProperty]
    private string _resultDetail = "";

    public ObservableCollection<GstStep> Steps { get; } = [];

    [ObservableProperty]
    private bool _hasSteps;

    [ObservableProperty]
    private bool _canMarkFiled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    public bool HasMessage => Message.Length > 0;

    public void Open(SpainPeriod period)
    {
        if (_data() is not { } data)
            return;
        _period = period;
        var t = LanguageServiceTranslationProvider.Instance;
        var form = SpainReturns.Build(data, period, t);
        Form = form;
        var currency = data.Settings.Localization.Currency;

        Title = "Modelo {0} · {1} · {2}".TranslateFormat(period.Code, SpainReturnsPageViewModel.WhatOf(period.Model), period.PeriodText);
        var nif = SpainCompany.Nif(data);
        Subtitle = "{0} · NIF {1} · Due {2}. Figures from your books, in euros.".TranslateFormat(
            data.Settings.Company.Name, nif ?? "—", period.Due.ToString("d MMMM yyyy", CultureInfo.CurrentCulture));

        Cards.Clear();
        foreach (var section in form.Sections)
            Cards.Add(new SpainCardItem(section.Number, section.Title, section.Columns,
                section.Lines.Select(line => new SpainLineItem(line, Columns(line, section.Columns.Count))).ToList(), section.Note));

        Tables.Clear();
        foreach (var table in form.Tables)
            Tables.Add(TableOf(table));

        var filed = SpainReturns.Filed(data, period);
        (ResultLabel, ResultAmount) = form.ResultKind switch
        {
            SpainResultKind.ToPay => ("To pay".Translate(), SpainReturnsPageViewModel.Money(form.Result, currency)),
            SpainResultKind.ToCarryForward => ("To carry forward to next quarter".Translate(), SpainReturnsPageViewModel.Money(-form.Result, currency)),
            SpainResultKind.ToRefund => ("To have refunded".Translate(), SpainReturnsPageViewModel.Money(-form.Result, currency)),
            SpainResultKind.Nothing => ("Nothing to pay".Translate(), SpainReturnsPageViewModel.Money(0, currency)),
            _ => (SpainReturnsPageViewModel.AmountText(form, filed, currency), "")
        };
        ResultDetail = ResultDetailOf(form, filed);

        Steps.Clear();
        if (filed == null)
            for (var i = 0; i < form.Steps.Count; i++)
                Steps.Add(new GstStep((i + 1).ToString(CultureInfo.CurrentCulture), form.Steps[i]));
        HasSteps = Steps.Count > 0;
        CanMarkFiled = filed == null && period.End < _today().Date;
        IsEnteringReceipt = false;
        Receipt = "";
        Message = "";
        IsOpen = true;
    }

    private IReadOnlyList<SpainBoxItem> Columns(SpainLine line, int count) =>
        Enumerable.Range(0, Math.Max(count, line.Boxes.Count))
            .Select(i => new SpainBoxItem(i < line.Boxes.Count ? line.Boxes[i] : null))
            .ToList();

    private static SpainTableItem TableOf(SpainTable table)
    {
        var widths = table.Columns.Select((c, i) => i switch
        {
            0 => 110d,
            1 => table.Columns.Count > 6 ? 250d : 290d,
            2 => 80d,
            3 => table.Columns.Count > 6 ? 50d : 200d,
            _ => table.Columns.Count > 6 ? 90d : 130d
        }).ToList();
        var amountFrom = 4;
        var headings = table.Columns.Select((c, i) => new SpainTableCellItem(c, widths[i], i >= amountFrom, true)).ToList();
        var rows = table.Rows.Select(row => new SpainTableRowItem(row.Select((cell, i) =>
            new SpainTableCellItem(cell.Amount is { } amount ? amount.ToString("N2", CultureInfo.CurrentCulture) : cell.Text ?? "", widths[i], cell.Amount != null)).ToList())).ToList();
        return new SpainTableItem(table.Title, headings, rows, table.Note);
    }

    private static string ResultDetailOf(SpainReturnForm form, SpainFiledReturn? filed)
    {
        var period = form.Period;
        if (filed != null)
            return "Filed on {0}.".TranslateFormat(filed.FiledOn.ToString("d MMMM yyyy", CultureInfo.CurrentCulture));
        var due = period.Due.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
        return form.ResultKind switch
        {
            SpainResultKind.ToPay when period.DebitBy is { } debit =>
                "Box {0}. File by {1} to have it debited from your account, or by {2} and pay at your bank."
                    .TranslateFormat(form.ResultBox ?? "", debit.ToString("d MMMM", CultureInfo.CurrentCulture), due),
            SpainResultKind.ToPay => "Box {0}. File and pay by {1}.".TranslateFormat(form.ResultBox ?? "", due),
            SpainResultKind.ToCarryForward => "Box 72. Next quarter's return takes it off what you owe. File by {0} even so.".TranslateFormat(due),
            SpainResultKind.ToRefund => "Box 73. The AEAT pays it into your account after you file, by {0}.".TranslateFormat(due),
            SpainResultKind.Nothing => "File by {0} even so.".TranslateFormat(due),
            _ => "File by {0}.".TranslateFormat(due)
        };
    }

    [RelayCommand]
    private async Task Copy(SpainBoxItem? box)
    {
        if (box is not { HasBox: true })
            return;
        Message = await App.CopyToClipboardAsync(box.Copied)
            ? "Box {0} copied: {1}".TranslateFormat(box.Number, box.Copied)
            : "";
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    /// <summary>True once Mark as filed was pressed, while the justificante is typed in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MarkFiledText))]
    private bool _isEnteringReceipt;

    /// <summary>The justificante's number (número de justificante) the Sede electrónica gives on filing.</summary>
    [ObservableProperty]
    private string _receipt = "";

    public string MarkFiledText => IsEnteringReceipt ? "Save as filed".Translate() : "Mark as filed".Translate();

    [RelayCommand]
    private void MarkAsFiled()
    {
        if (_period is not { } period || _data() is not { } data || Form is not { } form)
            return;
        if (!IsEnteringReceipt)
        {
            Receipt = "";
            IsEnteringReceipt = true;
            return;
        }
        var receipt = new string(Receipt.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (receipt.Length is > 0 and not 13)
        {
            Message = "A justificante has 13 digits, as the Sede electrónica shows it.".Translate();
            return;
        }
        SpainReturnsPageViewModel.RecordFiling(data, period, new SpainFiledReturn
        {
            Model = period.Code, Year = period.Year, Quarter = period.Quarter, FiledOn = _today().Date, Result = form.Result,
            Receipt = receipt.Length == 0 ? null : receipt
        });
        IsEnteringReceipt = false;
        IsOpen = false;
    }
}

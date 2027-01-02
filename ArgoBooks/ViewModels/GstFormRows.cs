using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A document behind a return line, shown when the line is opened.</summary>
public sealed record GstFormSource(string Title, string Detail, string A1, string A2, string A3, string A4, string A5)
{
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Columns the title may take: the first amount column too when this document has nothing in it.</summary>
    public int TitleSpan => A1.Length > 0 ? 1 : 2;
}

/// <summary>A line of a return window's table: its box number, what it is, and an amount for each of the table's columns.</summary>
public sealed partial class GstFormLine : ObservableObject
{
    public string Number { get; init; } = "";

    public required string Label { get; init; }

    public string Detail { get; init; } = "";

    public bool HasDetail => Detail.Length > 0;

    /// <summary>The portal fills this line from GSTR-1 and doesn't let it be changed.</summary>
    public bool IsLocked { get; init; }

    public bool IsTotal { get; init; }

    public string A1 { get; init; } = "";

    public string A2 { get; init; } = "";

    public string A3 { get; init; } = "";

    public string A4 { get; init; } = "";

    public string A5 { get; init; } = "";

    public IReadOnlyList<GstFormSource> Sources { get; init; } = [];

    public bool HasSources => Sources.Count > 0;

    public bool ShowsClosed => HasSources && !IsExpanded;

    public bool ShowsOpen => HasSources && IsExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClosed), nameof(ShowsOpen))]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>A table of a return, with headings for the amount columns it uses; an empty heading leaves its column blank.</summary>
public sealed class GstFormCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public string H1 { get; init; } = "";

    public string H2 { get; init; } = "";

    public string H3 { get; init; } = "";

    public string H4 { get; init; } = "";

    public string H5 { get; init; } = "";

    public required IReadOnlyList<GstFormLine> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;

    public bool NoteHasLock { get; init; }
}

/// <summary>A return's payment table: what each tax owes, what credit pays and what is left to pay in cash.</summary>
public sealed class GstPaymentCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public required IReadOnlyList<GstFormLine> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;
}

/// <summary>A numbered step in a window's "How to file".</summary>
public sealed record GstStep(string Number, string Text);

/// <summary>One code of GSTR-1's HSN summary.</summary>
public sealed record GstHsnRow(string Hsn, string Description, string Unit, string Quantity, string Rate, string Taxable, string Igst, string Cgst, string Sgst, bool IsTotal = false);

/// <summary>One kind of document in GSTR-1's Documents issued table.</summary>
public sealed record GstDocumentSeriesRow(string Document, string From, string To, string Total, string Cancelled, string Issued);

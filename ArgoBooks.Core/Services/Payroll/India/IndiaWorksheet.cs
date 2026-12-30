namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>A filled-in return or statement laid out as the form numbers it, which the payroll filings window shows and prints to PDF.</summary>
public sealed record IndiaWorksheet
{
    public string Title { get; init; } = "";

    /// <summary>The period and due date, or the employee and tax year.</summary>
    public string Subtitle { get; init; } = "";

    /// <summary>The business's name and address lines.</summary>
    public IReadOnlyList<string> Header { get; init; } = [];

    /// <summary>The form's identifying details, such as the TAN, the PTRC or the employee's PAN.</summary>
    public IReadOnlyList<IndiaWorksheetField> Fields { get; init; } = [];

    public IReadOnlyList<IndiaWorksheetSection> Sections { get; init; } = [];

    public string Footer { get; init; } = "";
}

public sealed record IndiaWorksheetField(string Label, string Value);

/// <param name="Columns">The heads of the value columns; the label column has none.</param>
public sealed record IndiaWorksheetSection(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IndiaWorksheetRow> Rows, string? Note = null);

/// <param name="Number">The form's own number for the line, such as "4(b)", or blank.</param>
public sealed record IndiaWorksheetRow(string Number, string Label, IReadOnlyList<string> Values, bool Bold = false);

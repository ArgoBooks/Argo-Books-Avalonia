namespace ArgoBooks.Core.Services.Spain;

/// <summary>The Spanish returns Argo works out, by the number the AEAT gives each model.</summary>
public enum SpainModel
{
    M303,
    M130,
    M111,
    M115,
    M390,
    M347,
    M190,
    M180
}

/// <summary>What a box holds, which decides how it is written.</summary>
public enum SpainBoxKind
{
    Money,
    Percent,
    Count
}

/// <summary>One numbered box of an AEAT form with the figure to type into it.</summary>
public sealed record SpainBox(string Number, decimal Value, SpainBoxKind Kind = SpainBoxKind.Money);

/// <summary>A document or sum behind a form line, shown when the line is opened.</summary>
public sealed record SpainSource(string Title, string? Detail, IReadOnlyList<decimal?> Values);

/// <summary>One line of a form: its label in plain words, the AEAT's own wording, and a box for each column, or none where the form leaves the column empty.</summary>
public sealed record SpainLine(string Label, string? FormWording, IReadOnlyList<SpainBox?> Boxes, bool IsTotal = false)
{
    public IReadOnlyList<SpainSource> Sources { get; init; } = [];
}

/// <summary>A part of a form, headed the way the AEAT heads it, with the columns its lines fill.</summary>
public sealed record SpainSection(string Number, string Title, IReadOnlyList<string> Columns, IReadOnlyList<SpainLine> Lines, string? Note = null);

/// <summary>A cell of a declared-parties table: text, or an amount.</summary>
public sealed record SpainCell(string? Text, decimal? Amount = null);

/// <summary>The list of third parties an informative return declares, such as Modelo 347's customers and suppliers.</summary>
public sealed record SpainTable(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<SpainCell>> Rows, string? Note = null);

/// <summary>What the return's result asks of the business.</summary>
public enum SpainResultKind
{
    ToPay,
    ToCarryForward,
    ToRefund,
    Nothing,
    Informative
}

/// <summary>A Spanish return worked out from the books, box by box, ready to copy into the AEAT's form.</summary>
public sealed class SpainReturnForm
{
    public required SpainPeriod Period { get; init; }

    public List<SpainSection> Sections { get; } = [];

    public List<SpainTable> Tables { get; } = [];

    /// <summary>The box the result is typed into, such as 71 for Modelo 303.</summary>
    public string? ResultBox { get; init; }

    public decimal Result { get; init; }

    public SpainResultKind ResultKind { get; init; }

    /// <summary>The steps to file it in the Sede electrónica, in order.</summary>
    public List<string> Steps { get; } = [];
}

/// <summary>One return for one period, with the dates it is due.</summary>
public sealed record SpainPeriod(SpainModel Model, int Year, int Quarter)
{
    public bool IsAnnual => Quarter == 0;

    public DateTime Start => IsAnnual ? new DateTime(Year, 1, 1) : new DateTime(Year, (Quarter - 1) * 3 + 1, 1);

    public DateTime End => IsAnnual ? new DateTime(Year, 12, 31) : Start.AddMonths(3).AddDays(-1);

    /// <summary>The model's number, as the Sede electrónica lists it.</summary>
    public string Code => Model.ToString()[1..];

    /// <summary>The period as the AEAT writes it: 4T for the fourth quarter, or the year for an annual return.</summary>
    public string PeriodText => IsAnnual ? Year.ToString() : $"{Quarter}T {Year}";

    /// <summary>The last day to file, moved to the next working day when it falls on a weekend.</summary>
    public DateTime Due => WorkingDay(NominalDue);

    /// <summary>The last day to file and have the payment debited from the business's account, for a return that can be paid that way.</summary>
    public DateTime? DebitBy => Model is SpainModel.M303 or SpainModel.M130 or SpainModel.M111 or SpainModel.M115
        ? NominalDebit.AddDays((Due - NominalDue).Days)
        : null;

    private DateTime NominalDue => Model switch
    {
        SpainModel.M390 => new DateTime(Year + 1, 1, 30),
        SpainModel.M190 or SpainModel.M180 => new DateTime(Year + 1, 1, 31),
        SpainModel.M347 => new DateTime(Year + 1, 3, 1).AddDays(-1),
        SpainModel.M303 or SpainModel.M130 when Quarter == 4 => new DateTime(Year + 1, 1, 30),
        _ => End.AddDays(20)
    };

    private DateTime NominalDebit => Model is SpainModel.M303 or SpainModel.M130 && Quarter == 4
        ? new DateTime(Year + 1, 1, 25)
        : End.AddDays(15);

    private static DateTime WorkingDay(DateTime day) => day.DayOfWeek switch
    {
        DayOfWeek.Saturday => day.AddDays(2),
        DayOfWeek.Sunday => day.AddDays(1),
        _ => day
    };
}

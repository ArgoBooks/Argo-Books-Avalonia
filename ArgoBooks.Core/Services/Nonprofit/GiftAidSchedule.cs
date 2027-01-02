using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>One line of HMRC's Gift Aid schedule, cut to the lengths and forms its guidance sets.</summary>
public sealed record GiftAidScheduleRow(string Title, string FirstName, string LastName, string House, string Postcode, DateTime Date, decimal Amount);

/// <summary>Fills HMRC's own Gift Aid schedule spreadsheet, which Charities Online takes only in its original layout and sheet name.</summary>
public static partial class GiftAidSchedule
{
    /// <summary>The sheet name HMRC's upload looks for; the schedule is refused if it changes.</summary>
    public const string SheetName = "R68GAD_V1_00_0_EN";

    /// <summary>The row of the first donation, counted from 1 as the spreadsheet shows it.</summary>
    public const int FirstDonationRow = 25;

    /// <summary>The row of the "Earliest donation date in the period of claim" box.</summary>
    public const int EarliestDateRow = 13;

    private const int TitleColumn = 2;
    private const int EarliestDateColumn = 3;

    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    public static string FileName(DateTime on) => $"Gift-Aid-schedule-{on:yyyy-MM-dd}.ods";

    /// <summary>Whether HMRC's schedule has what it needs for the donor: a house name or number and a postcode, or an address abroad.</summary>
    public static bool HasScheduleAddress(Customer donor) =>
        !IsUk(donor) ? !string.IsNullOrWhiteSpace(donor.Address.Street) : House(donor.Address.Street).Length > 0 && Postcode(donor.Address.ZipCode).Length > 0;

    public static bool IsUk(Customer donor) =>
        string.IsNullOrWhiteSpace(donor.Address.Country) || Countries.Find(donor.Address.Country)?.Code is "GB" or "IM" or "JE" or "GG";

    /// <summary>A donation as the schedule lists it: a title of up to 4 characters, a first name with no spaces, a surname with spaces for hyphens, the house name or number, and the postcode in capitals with its space, or X for a donor abroad.</summary>
    public static GiftAidScheduleRow RowFor(GiftAidDonation donation)
    {
        var donor = donation.Donor;
        var (title, first, surname) = GiftAidDeclarationPdf.SplitName(donor.Name);
        var firstWord = first.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var uk = IsUk(donor);
        // Donors in the Isle of Man and the Channel Islands are listed without a postcode, as HMRC's guidance asks.
        var postcode = !uk ? "X" : Countries.Find(donor.Address.Country)?.Code is "IM" or "JE" or "GG" ? string.Empty : Postcode(donor.Address.ZipCode);
        var house = uk
            ? House(donor.Address.Street)
            : string.Join(", ", new[] { donor.Address.Street, donor.Address.City, donor.Address.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new GiftAidScheduleRow(Cut(title, 4), Cut(firstWord, 35), Cut(surname.Replace('-', ' '), 35), Cut(house, 40), postcode,
            donation.Revenue.Date.Date, Math.Round(donation.Amount, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>The house name or number from the first line of an address: its leading number such as 152A, or the part before the first comma.</summary>
    public static string House(string? street)
    {
        var line = (street ?? string.Empty).Split('\n')[0].Trim();
        if (line.Length == 0)
            return string.Empty;
        var number = HouseNumber().Match(line);
        if (number.Success)
            return number.Groups[1].Value.ToUpperInvariant();
        return line.Split(',')[0].Trim();
    }

    /// <summary>A UK postcode in capitals with one space before its last three characters, or empty when it isn't one.</summary>
    public static string Postcode(string? postcode)
    {
        var compact = new string((postcode ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return compact.Length is >= 5 and <= 7 ? compact[..^3] + " " + compact[^3..] : string.Empty;
    }

    /// <summary>HMRC's schedule filled in with up to 1,000 donations and the earliest donation date.</summary>
    public static byte[] Write(IReadOnlyList<GiftAidDonation> donations)
    {
        ArgumentNullException.ThrowIfNull(donations);
        if (donations.Count is 0 or > GiftAid.ScheduleRows)
            throw new ArgumentException($"A schedule lists between 1 and {GiftAid.ScheduleRows} donations.", nameof(donations));

        using var template = Assembly.GetExecutingAssembly().GetManifestResourceStream("ArgoBooks.Core.Resources.Nonprofit.gift-aid-schedule.ods")
                             ?? throw new InvalidOperationException("The Gift Aid schedule template is missing.");
        using var source = new ZipArchive(template, ZipArchiveMode.Read);
        var content = XDocument.Load(source.GetEntry("content.xml")!.Open());
        var sheet = content.Descendants(Table + "table").Single(t => (string?)t.Attribute(Table + "name") == SheetName);
        var rows = ExpandRows(sheet);

        var earliest = donations.Min(d => d.Revenue.Date.Date);
        SetDate(Cell(rows[EarliestDateRow - 1], EarliestDateColumn), earliest);
        for (var i = 0; i < donations.Count; i++)
        {
            var line = RowFor(donations[i]);
            var row = rows[FirstDonationRow - 1 + i];
            SetText(Cell(row, TitleColumn), line.Title);
            SetText(Cell(row, TitleColumn + 1), line.FirstName);
            SetText(Cell(row, TitleColumn + 2), line.LastName);
            SetText(Cell(row, TitleColumn + 3), line.House);
            SetText(Cell(row, TitleColumn + 4), line.Postcode);
            SetDate(Cell(row, TitleColumn + 7), line.Date);
            SetAmount(Cell(row, TitleColumn + 8), line.Amount);
        }
        SetAmount(TotalCell(rows), donations.Sum(d => Math.Round(d.Amount, 2, MidpointRounding.AwayFromZero)), currency: true);

        using var output = new MemoryStream();
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            // An OpenDocument file must start with its media type, stored uncompressed.
            CopyEntry(source.GetEntry("mimetype")!, target, CompressionLevel.NoCompression);
            foreach (var entry in source.Entries.Where(e => e.FullName != "mimetype"))
            {
                if (entry.FullName == "content.xml")
                {
                    using var stream = target.CreateEntry("content.xml", CompressionLevel.Optimal).Open();
                    content.Save(stream, SaveOptions.DisableFormatting);
                }
                else
                {
                    CopyEntry(entry, target, CompressionLevel.Optimal);
                }
            }
        }
        return output.ToArray();
    }

    private static void CopyEntry(ZipArchiveEntry entry, ZipArchive target, CompressionLevel level)
    {
        using var from = entry.Open();
        using var to = target.CreateEntry(entry.FullName, level).Open();
        from.CopyTo(to);
    }

    /// <summary>The sheet's rows, each written out on its own so a row can be filled without touching its neighbours.</summary>
    private static List<XElement> ExpandRows(XElement sheet)
    {
        var rows = new List<XElement>();
        foreach (var row in sheet.Descendants(Table + "table-row").ToList())
        {
            if (rows.Count >= FirstDonationRow + GiftAid.ScheduleRows)
                break;
            var repeat = (int?)row.Attribute(Table + "number-rows-repeated") ?? 1;
            // Only the short runs above the table need splitting; the long run below it is never written to.
            if (repeat > 1 && rows.Count + repeat <= FirstDonationRow + GiftAid.ScheduleRows)
            {
                row.SetAttributeValue(Table + "number-rows-repeated", null);
                var copies = Enumerable.Range(1, repeat - 1).Select(_ => new XElement(row)).ToList();
                row.AddAfterSelf(copies);
                rows.Add(row);
                rows.AddRange(copies);
                continue;
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>The cell at a column, counted from 0, with any run of repeated cells split so it stands alone.</summary>
    private static XElement Cell(XElement row, int column)
    {
        var index = 0;
        foreach (var cell in row.Elements().Where(e => e.Name == Table + "table-cell" || e.Name == Table + "covered-table-cell").ToList())
        {
            var repeat = (int?)cell.Attribute(Table + "number-columns-repeated") ?? 1;
            if (column < index + repeat)
            {
                if (repeat == 1)
                    return cell;
                var before = column - index;
                var after = repeat - before - 1;
                cell.SetAttributeValue(Table + "number-columns-repeated", null);
                var target = new XElement(cell);
                if (before > 0)
                {
                    var head = new XElement(cell);
                    if (before > 1)
                        head.SetAttributeValue(Table + "number-columns-repeated", before);
                    cell.AddBeforeSelf(head);
                }
                if (after > 0)
                {
                    var tail = new XElement(cell);
                    if (after > 1)
                        tail.SetAttributeValue(Table + "number-columns-repeated", after);
                    cell.AddAfterSelf(tail);
                }
                cell.ReplaceWith(target);
                return target;
            }
            index += repeat;
        }
        throw new InvalidOperationException($"The schedule has no cell in column {column + 1}.");
    }

    private static XElement TotalCell(List<XElement> rows) =>
        rows.SelectMany(r => r.Elements(Table + "table-cell"))
            .First(c => ((string?)c.Attribute(Table + "formula"))?.Contains("SUM", StringComparison.Ordinal) == true);

    private static void Clear(XElement cell)
    {
        cell.Elements(Text + "p").Remove();
        cell.SetAttributeValue(Office + "value-type", null);
        cell.SetAttributeValue(Office + "value", null);
        cell.SetAttributeValue(Office + "date-value", null);
        cell.SetAttributeValue(Office + "string-value", null);
        cell.SetAttributeValue(Office + "currency", null);
    }

    private static void SetText(XElement cell, string value)
    {
        Clear(cell);
        if (value.Length == 0)
            return;
        cell.SetAttributeValue(Office + "value-type", "string");
        cell.Add(new XElement(Text + "p", value));
    }

    private static void SetDate(XElement cell, DateTime date)
    {
        Clear(cell);
        cell.SetAttributeValue(Office + "value-type", "date");
        cell.SetAttributeValue(Office + "date-value", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cell.Add(new XElement(Text + "p", date.ToString("dd/MM/yy", CultureInfo.InvariantCulture)));
    }

    private static void SetAmount(XElement cell, decimal amount, bool currency = false)
    {
        Clear(cell);
        cell.SetAttributeValue(Office + "value-type", currency ? "currency" : "float");
        if (currency)
            cell.SetAttributeValue(Office + "currency", "GBP");
        cell.SetAttributeValue(Office + "value", amount.ToString(CultureInfo.InvariantCulture));
        cell.Add(new XElement(Text + "p", (currency ? "£" : string.Empty) + amount.ToString("0.00", CultureInfo.InvariantCulture)));
    }

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];

    [GeneratedRegex(@"^(\d+[A-Za-z]?)\b")]
    private static partial Regex HouseNumber();
}

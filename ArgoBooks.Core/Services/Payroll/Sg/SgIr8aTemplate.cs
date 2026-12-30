using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Fetches IRAS's IR8A import workbook and fills copies of it, changing only the cells that hold employees so its lists, checks and protection stay as IRAS made them.</summary>
public static class SgIr8aTemplate
{
    /// <summary>The name the downloaded template is kept under in the cache folder.</summary>
    public const string FileName = "ir8a-import-template.xlsx";

    public const string Ir8aSheet = "IR8A";

    public const string AccommodationSheet = "Appendix 8A(Accommodation)";

    public const string HotelSheet = "Appendix 8A(Hotel & Others)";

    private const int HeaderRow = 5;

    private const int FirstRow = 6;

    // IRAS's workbook has rows for 200 employees, which the edition's limit falls back to.
    private const int TemplateRows = 200;

    private const int MaxAccommodations = 10;

    private static readonly string[] Ir8aColumns =
    [
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P", "Q", "R", "S", "T", "U", "V",
        "W", "X", "Y", "Z", "AA", "AB", "AC", "AD", "AE", "AF", "AG", "AH", "AI", "AJ", "AK", "AL", "AM", "AN", "AO", "AP", "AQ", "AR",
    ];

    // Each Appendix 8A column written, with the start of its header, so a column IRAS moves is caught before anything is written.
    private static readonly (string Column, string Header)[] AccommodationColumns =
    [
        ("A", "*ID Type"), ("B", "*ID No."), ("C", "Accommodation ID"), ("D", "1. Address"), ("E", "Occupation From"), ("F", "Occupation to"),
        ("H", "No.of employees sharing"), ("L", "2c."), ("N", "2e."), ("P", "2g."), ("Q", "2h."), ("R", "2i."),
    ];

    private static readonly (string Column, string Header)[] HotelColumns =
    [
        ("A", "*ID Type"), ("B", "*ID No."), ("D", "3a."), ("E", "3b."), ("G", "4a."), ("H", "4b."), ("I", "4c."), ("J", "4d."),
        ("K", "4e."), ("L", "4f."), ("M", "4g."), ("N", "4h."), ("O", "4i."), ("P", "4j."),
    ];

    /// <summary>Downloads the edition's template and keeps a copy in the cache folder; offline, or when the download is not a workbook, the copy kept last time; null with neither.</summary>
    public static async Task<byte[]?> GetAsync(SgIr8aRules rules, string cacheFolder, HttpMessageHandler? handler = null)
    {
        string cached = Path.Combine(cacheFolder, FileName);
        byte[]? downloaded = await DownloadAsync(rules.TemplateUrl, handler).ConfigureAwait(false);
        if (downloaded != null)
        {
            Keep(cached, downloaded);
            return downloaded;
        }

        try
        {
            return File.Exists(cached) ? await File.ReadAllBytesAsync(cached).ConfigureAwait(false) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Why the workbook isn't the layout the edition describes, in English for the log; null when it is.</summary>
    public static string? LayoutProblem(byte[] workbook, SgIr8aRules rules)
    {
        if (rules.Headers.Count != Ir8aColumns.Length)
        {
            return $"The edition lists {rules.Headers.Count} IR8A headers; Argo Books fills {Ir8aColumns.Length}.";
        }

        SpreadsheetDocument document;
        try
        {
            document = SpreadsheetDocument.Open(new MemoryStream(workbook, writable: false), false);
        }
        catch (Exception e) when (IsBadPackage(e))
        {
            return "The file is not an Excel workbook.";
        }

        using (document)
        {
            WorkbookPart? book = document.WorkbookPart;
            if (book == null)
            {
                return "The file has no workbook.";
            }

            foreach (string name in new[] { Ir8aSheet, AccommodationSheet, HotelSheet })
            {
                if (SheetPart(book, name) == null)
                {
                    return $"The workbook has no {name} sheet.";
                }
            }

            SheetData ir8a = Data(SheetPart(book, Ir8aSheet)!);
            string version = CellText(book, FindCell(ir8a, 1, "A"));
            if (!string.Equals(version.Trim(), rules.TemplateVersion.Trim(), StringComparison.Ordinal))
            {
                return $"IR8A!A1 is \"{version}\", not \"{rules.TemplateVersion}\".";
            }

            for (int i = 0; i < Ir8aColumns.Length; i++)
            {
                string header = CellText(book, FindCell(ir8a, HeaderRow, Ir8aColumns[i]));
                if (!string.Equals(header.Trim(), rules.Headers[i].Trim(), StringComparison.Ordinal))
                {
                    return $"IR8A!{Ir8aColumns[i]}{HeaderRow} is \"{header}\", not \"{rules.Headers[i]}\".";
                }
            }

            Row? headers = FindRow(ir8a, HeaderRow);
            if (headers?.Elements<Cell>().FirstOrDefault(c => ColumnNumber(c.CellReference?.Value) > Ir8aColumns.Length && CellText(book, c).Trim().Length > 0) is { } extra)
            {
                return $"IR8A has a column after AR: {extra.CellReference?.Value}.";
            }

            return HeaderProblem(book, AccommodationSheet, AccommodationColumns) ?? HeaderProblem(book, HotelSheet, HotelColumns);
        }
    }

    /// <summary>Copies of the template holding everyone not reported on an IR21, at most the edition's limit to a copy, each numbered from record 1.</summary>
    /// <param name="benefits">Each employee's Appendix 8A benefits by employee id, which the portal adds up into IR8A d8.</param>
    /// <exception cref="SgPayrollNotSupportedException">The template is not the layout the edition describes.</exception>
    public static IReadOnlyList<byte[]> Fill(byte[] template, IReadOnlyList<SgIr8aFigures> rows, SgIr8aRules rules, IReadOnlyDictionary<string, SgYearBenefits>? benefits = null)
    {
        if (LayoutProblem(template, rules) is { } problem)
        {
            throw new SgPayrollNotSupportedException(problem);
        }

        int perFile = rules.MaxRecordsPerFile > 0 ? rules.MaxRecordsPerFile : TemplateRows;
        return rows
            .Where(r => !r.OnIr21)
            .Chunk(perFile)
            .Select(chunk => FillOne(template, chunk, rules, benefits))
            .ToList();
    }

    private static byte[] FillOne(byte[] template, SgIr8aFigures[] rows, SgIr8aRules rules, IReadOnlyDictionary<string, SgYearBenefits>? benefits)
    {
        using var stream = new MemoryStream();
        stream.Write(template, 0, template.Length);
        stream.Position = 0;

        // Saving the SDK's own model rewrites a whole part in its own style, so only the edited sheets are written back, as text.
        using (SpreadsheetDocument document = SpreadsheetDocument.Open(stream, true, new OpenSettings { AutoSave = false }))
        {
            WorkbookPart book = document.WorkbookPart!;
            var ir8a = new SheetXml(SheetPart(book, Ir8aSheet)!);
            for (int i = 0; i < rows.Length; i++)
            {
                WriteIr8a(ir8a, FirstRow + i, i + 1, rows[i].Rounded(), rules);
            }

            ir8a.Save();

            var withBenefits = rows
                .Select(r => (Figures: r, Benefits: benefits?.GetValueOrDefault(r.EmployeeId)))
                .Where(p => p.Benefits != null)
                .Select(p => (p.Figures, Benefits: p.Benefits!))
                .ToList();
            if (withBenefits.Count > 0)
            {
                WriteAppendix8A(book, withBenefits);
            }
        }

        return stream.ToArray();
    }

    private static void WriteIr8a(SheetXml data, int row, int record, SgIr8aFigures f, SgIr8aRules rules)
    {
        data.SetNumber(row, "A", record);
        data.SetText(row, "B", IdType(f.IdType));
        data.SetText(row, "C", f.IdNumber);
        data.SetText(row, "D", Cut(f.Name, 80));
        data.SetText(row, "E", f.Sex == SgSex.Male ? "Male" : "Female");
        data.SetDate(row, "F", f.DateOfBirth);
        data.SetText(row, "G", Cut(f.Designation, 30));
        if (f.Address.Length > 0 && SgIds.IsPostalCode(f.PostalCode))
        {
            data.SetText(row, "H", "Local Address");
            data.SetText(row, "I", Cut(f.Address, 90));
            data.SetText(row, "J", f.PostalCode);
        }

        data.SetDate(row, "L", f.Commencement);
        data.SetDate(row, "M", f.Cessation);

        // The bank box takes only a name from IRAS's list, spelt as the list spells it.
        SgBank? bank = rules.Banks.FirstOrDefault(b => string.Equals(b.Name, f.BankName, StringComparison.OrdinalIgnoreCase));
        data.SetText(row, "N", bank?.Name ?? string.Empty);

        data.SetAmount(row, "O", f.Salary);
        data.SetAmount(row, "P", f.Bonus);
        data.SetAmount(row, "R", f.DirectorFees);
        data.SetAmount(row, "U", f.Allowances);
        data.SetAmount(row, "V", f.Commission);
        data.SetAmount(row, "X", f.LumpSum);
        data.SetAmount(row, "Z", f.LossOfOffice);
        data.SetAmount(row, "AB", f.Pension);
        data.SetNumber(row, "AD", f.ExcessCpf);
        data.SetAmount(row, "AO", f.EmployeeCpf);
        data.SetAmount(row, "AP", f.Donations);
        data.SetAmount(row, "AQ", f.MosqueBuildingFund);
        data.SetNumber(row, "AR", 0m);
    }

    private static void WriteAppendix8A(WorkbookPart book, List<(SgIr8aFigures Figures, SgYearBenefits Benefits)> rows)
    {
        var accommodation = new SheetXml(SheetPart(book, AccommodationSheet)!);
        int next = 2;
        foreach ((SgIr8aFigures f, SgYearBenefits b) in rows)
        {
            int number = 0;
            foreach (SgAccommodation place in b.Accommodation.Take(MaxAccommodations))
            {
                number++;
                accommodation.SetText(next, "A", IdType(f.IdType));
                accommodation.SetText(next, "B", f.IdNumber);
                accommodation.SetText(next, "C", number.ToString(CultureInfo.InvariantCulture));
                accommodation.SetText(next, "D", place.Address.Trim());
                accommodation.SetDate(next, "E", place.From);
                accommodation.SetDate(next, "F", place.To);
                accommodation.SetNumber(next, "H", place.EmployeesSharing);
                accommodation.SetAmount(next, "L", place.RentPaidByEmployer);
                accommodation.SetAmount(next, "N", place.RentPaidByEmployee);
                accommodation.SetAmount(next, "P", place.Utilities);
                accommodation.SetAmount(next, "Q", place.Driver);
                accommodation.SetAmount(next, "R", place.Servant);
                next++;
            }
        }

        accommodation.Save();

        var hotel = new SheetXml(SheetPart(book, HotelSheet)!);
        next = 2;
        foreach ((SgIr8aFigures f, SgYearBenefits b) in rows)
        {
            decimal[] others = [b.HotelCost, b.HotelPaidByEmployee, b.LeavePassages, b.InterestPaid, b.InsurancePremiums, b.Holidays, b.Education, b.ClubFees, b.AssetGains, b.MotorVehicle, b.CarBenefit, b.OtherBenefits];
            if (others.All(a => a == 0m))
            {
                continue;
            }

            hotel.SetText(next, "A", IdType(f.IdType));
            hotel.SetText(next, "B", f.IdNumber);
            hotel.SetAmount(next, "D", b.HotelCost);
            hotel.SetAmount(next, "E", b.HotelPaidByEmployee);
            hotel.SetAmount(next, "G", b.LeavePassages);
            hotel.SetAmount(next, "H", b.InterestPaid);
            hotel.SetAmount(next, "I", b.InsurancePremiums);
            hotel.SetAmount(next, "J", b.Holidays);
            hotel.SetAmount(next, "K", b.Education);
            hotel.SetAmount(next, "L", b.ClubFees);
            hotel.SetAmount(next, "M", b.AssetGains);
            hotel.SetAmount(next, "N", b.MotorVehicle);
            hotel.SetAmount(next, "O", b.CarBenefit);
            hotel.SetAmount(next, "P", b.OtherBenefits);
            next++;
        }

        hotel.Save();
    }

    // The dropdown's own text, which the portal reads rather than a code.
    private static string IdType(SgIdType type) => type switch
    {
        SgIdType.Fin => "FIN",
        SgIdType.MalaysianIc => "Malaysian IC",
        SgIdType.Passport => "Passport No",
        _ => "NRIC",
    };

    private static string? HeaderProblem(WorkbookPart book, string sheet, (string Column, string Header)[] columns)
    {
        SheetData data = Data(SheetPart(book, sheet)!);
        foreach ((string column, string start) in columns)
        {
            string header = CellText(book, FindCell(data, 1, column)).Trim();
            if (!header.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            {
                return $"{sheet}!{column}1 is \"{header}\", which should start \"{start}\".";
            }
        }

        return null;
    }

    private static async Task<byte[]?> DownloadAsync(string url, HttpMessageHandler? handler)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        try
        {
            using HttpClient http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = TimeSpan.FromSeconds(30);
            using HttpResponseMessage response = await http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            return IsWorkbook(bytes) ? bytes : null;
        }
        catch (Exception)
        {
            // Offline, timed out or refused: the copy kept last time is used instead.
            return null;
        }
    }

    private static bool IsWorkbook(byte[] bytes)
    {
        try
        {
            using SpreadsheetDocument document = SpreadsheetDocument.Open(new MemoryStream(bytes, writable: false), false);
            return document.WorkbookPart?.Workbook != null;
        }
        catch (Exception e) when (IsBadPackage(e))
        {
            return false;
        }
    }

    private static bool IsBadPackage(Exception e) => e is OpenXmlPackageException or InvalidDataException or FormatException or IOException or ArgumentException;

    private static void Keep(string path, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string partial = path + ".part";
            File.WriteAllBytes(partial, bytes);
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The download is still used this time; only the offline copy is missed.
        }
    }

    private static WorksheetPart? SheetPart(WorkbookPart book, string name)
    {
        Sheet? sheet = book.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault(s => s.Name?.Value == name);
        return sheet?.Id?.Value is { } id && book.GetPartById(id) is WorksheetPart part ? part : null;
    }

    private static SheetData Data(WorksheetPart part) => part.Worksheet.GetFirstChild<SheetData>() ?? new SheetData();

    private static Row? FindRow(SheetData data, int row) => data.Elements<Row>().FirstOrDefault(r => r.RowIndex?.Value == (uint)row);

    private static Cell? FindCell(SheetData data, int row, string column) =>
        FindRow(data, row)?.Elements<Cell>().FirstOrDefault(c => c.CellReference?.Value == column + row);

    private static string CellText(WorkbookPart book, Cell? cell)
    {
        if (cell == null)
        {
            return string.Empty;
        }

        if (cell.DataType?.Value == CellValues.SharedString)
        {
            SharedStringItem? item = int.TryParse(cell.CellValue?.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
                ? book.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().ElementAtOrDefault(index)
                : null;
            return item == null ? string.Empty : string.Concat(item.Elements<Text>().Select(t => t.Text).Concat(item.Elements<Run>().Select(r => r.Text?.Text ?? string.Empty)));
        }

        if (cell.DataType?.Value == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText ?? string.Empty;
        }

        return cell.CellValue?.Text ?? string.Empty;
    }

    private static int ColumnNumber(string? reference)
    {
        int number = 0;
        foreach (char c in reference ?? string.Empty)
        {
            if (c is < 'A' or > 'Z')
            {
                break;
            }

            number = number * 26 + (c - 'A' + 1);
        }

        return number;
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length].TrimEnd();
    /// <summary>One worksheet's XML, edited as text so every attribute, prefix and extension IRAS wrote is kept as it was.</summary>
    private sealed class SheetXml
    {
        private readonly WorksheetPart _part;
        private readonly XDocument _xml;
        private readonly XNamespace _ns;
        private readonly XElement _rows;
        private readonly Dictionary<int, XElement> _byNumber = [];

        public SheetXml(WorksheetPart part)
        {
            _part = part;
            using (Stream stream = part.GetStream(FileMode.Open, FileAccess.Read))
            {
                _xml = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
            }

            XElement root = _xml.Root!;
            _ns = root.Name.Namespace;
            _rows = root.Element(_ns + "sheetData") ?? throw new InvalidDataException("The worksheet has no sheetData.");
            foreach (XElement row in _rows.Elements(_ns + "row"))
            {
                if (int.TryParse((string?)row.Attribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                {
                    _byNumber[number] = row;
                }
            }
        }

        public void Save()
        {
            using Stream stream = _part.GetStream(FileMode.Create, FileAccess.Write);
            using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
            _xml.Save(writer);
        }

        public void SetText(int row, string column, string text)
        {
            string clean = new(text.Where(c => !char.IsControl(c)).ToArray());
            if (clean.Length == 0)
            {
                return;
            }

            var value = new XElement(_ns + "t", clean);
            if (clean != clean.Trim())
            {
                value.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            }

            XElement cell = CellAt(row, column);
            cell.RemoveNodes();
            cell.SetAttributeValue("t", "inlineStr");
            cell.Add(new XElement(_ns + "is", value));
        }

        // Dates go in as yyyy-MM-dd text, the form IRAS's instructions give.
        public void SetDate(int row, string column, DateTime? date)
        {
            if (date is { } day)
            {
                SetText(row, column, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
        }

        // An empty box is left blank, because a zero in some boxes, such as director's fees, makes the portal ask for the dates that go with them.
        public void SetAmount(int row, string column, decimal amount)
        {
            if (amount != 0m)
            {
                SetNumber(row, column, amount);
            }
        }

        public void SetNumber(int row, string column, decimal amount)
        {
            XElement cell = CellAt(row, column);
            cell.RemoveNodes();
            cell.SetAttributeValue("t", null);
            cell.Add(new XElement(_ns + "v", decimal.Round(amount, 2).ToString("0.##", CultureInfo.InvariantCulture)));
        }

        private XElement CellAt(int row, string column)
        {
            XElement line = RowAt(row);
            string reference = column + row.ToString(CultureInfo.InvariantCulture);
            if (line.Elements(_ns + "c").FirstOrDefault(c => (string?)c.Attribute("r") == reference) is { } cell)
            {
                return cell;
            }

            cell = new XElement(_ns + "c", new XAttribute("r", reference));
            int number = ColumnNumber(reference);
            if (line.Elements(_ns + "c").FirstOrDefault(c => ColumnNumber((string?)c.Attribute("r")) > number) is { } after)
            {
                after.AddBeforeSelf(cell);
            }
            else
            {
                line.Add(cell);
            }

            return cell;
        }

        private XElement RowAt(int row)
        {
            if (_byNumber.TryGetValue(row, out XElement? line))
            {
                return line;
            }

            line = new XElement(_ns + "row", new XAttribute("r", row.ToString(CultureInfo.InvariantCulture)));
            if (_byNumber.Where(p => p.Key > row).OrderBy(p => p.Key).Select(p => p.Value).FirstOrDefault() is { } after)
            {
                after.AddBeforeSelf(line);
            }
            else
            {
                _rows.Add(line);
            }

            _byNumber[row] = line;
            return line;
        }
    }
}

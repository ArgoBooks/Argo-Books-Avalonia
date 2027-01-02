using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Writes the EMP501 import file e@syFile Employer reads: an employer header, one record per certificate and a trailer, as SARS's BRS 25.3.0 sets out.</summary>
public static class ZaEasyFileWriter
{
    private const string Crlf = "\r\n";

    /// <param name="period"><see cref="ZaCertificates.InterimPeriod"/> or <see cref="ZaCertificates.AnnualPeriod"/>, the reconciliation the file is for.</param>
    /// <param name="test">Marks the file TEST, which e@syFile checks without submitting.</param>
    public static byte[] Write(CompanyData data, IReadOnlyList<ZaCertificate> certificates, int taxYear, string period, bool test)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        var text = new StringBuilder();
        text.Append(Header(data, setup, taxYear, period, test)).Append(Crlf);
        foreach (ZaCertificate certificate in certificates)
        {
            text.Append(Certificate(certificate, HasSdl(setup), HasUif(setup))).Append(Crlf);
        }

        text.Append(new Record().Number("6010", (certificates.Count + 1).ToString(CultureInfo.InvariantCulture)).End()).Append(Crlf);
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private static string Header(CompanyData data, ZaPayrollSetup setup, int taxYear, string period, bool test)
    {
        string contact = setup.ContactName?.Trim() ?? string.Empty;
        int lastSpace = contact.LastIndexOf(' ');
        ZaAddress address = ZaCertificates.BusinessAddress(data);
        int month = period == ZaCertificates.InterimPeriod ? (taxYear - 1) * 100 + 8 : taxYear * 100 + 2;

        var record = new Record()
            .Text("2010", Blank(setup.TradingName) ?? data.Settings.Company.Name, 90)
            .Text("2015", test ? "TEST" : "LIVE", 4)
            .Number("2020", ZaCertificates.Digits(setup.PayeReference))
            .Text("2022", HasSdl(setup) ? setup.SdlReference : null, 10)
            .Text("2024", HasUif(setup) ? setup.UifReference : null, 10)
            .Name("2025", lastSpace > 0 ? contact[..lastSpace] : contact, 50, IsAlpha)
            .Name("2036", lastSpace > 0 ? contact[(lastSpace + 1)..] : contact, 50, IsAlpha)
            .Name("2038", setup.ContactPosition, 50, IsAlpha)
            .Text("2026", ZaCertificates.Telephone(setup.ContactPhone ?? data.Settings.Company.Phone), 15)
            .Text("2027", Email(setup.ContactEmail ?? data.Settings.Company.Email), 70)
            .Text("2028", "Argo Robots", 70)
            .Text("2029", "Argo Books " + AppInfo.VersionNumber, 70)
            .Number("2030", taxYear.ToString(CultureInfo.InvariantCulture))
            .Number("2031", month.ToString(CultureInfo.InvariantCulture))
            .Text("2082", ZaCertificates.Digits(setup.Sic7Code), 5)
            .Text("2037", "N", 1);
        Address(record, ["2061", "2062", "2063", "2064", "2065", "2066", "2080", "2081"], address);
        return record.End();
    }

    private static string Certificate(ZaCertificate c, bool hasSdl, bool hasUif)
    {
        bool irp5 = c.Kind == ZaCertificateKind.Irp5;
        var record = new Record()
            .Text("3010", c.Number, 30)
            .Text("3015", irp5 ? "IRP5" : "IT3(a)", 6)
            .Text("3020", c.Nature, 1)
            .Number("3025", c.TaxYear.ToString(CultureInfo.InvariantCulture))
            .Text("3026", c.EtiIndicator is { } eti ? YesNo(eti) : null, 1)
            .Name("3030", c.Surname, 120, IsSurname)
            .Name("3040", c.FirstNames, 90, IsAlpha)
            .Text("3050", c.Initials, 5)
            .Number("3060", ZaCertificates.Digits(c.IdNumber))
            .Text("3070", c.PassportNumber?.Replace(" ", string.Empty), 18)
            .Text("3075", c.PassportNumber == null ? null : c.PassportCountry, 3);

        // An alternate identification is written only for an asylum seeker's permit, since SARS's two rules for it contradict each other for everyone else.
        if (c.Nature == "M" && c.PermitNumber != null)
        {
            record.Number("3065", "3").Text("3066", c.PermitNumber, 30);
        }

        record
            .Number("3080", Date(c.DateOfBirth))
            .Number("3100", ZaCertificates.Digits(c.IncomeTaxNumber))
            .Text("3263", ZaCertificates.Digits(c.Sic7Code), 5)
            .Text("3125", Email(c.Email), 70)
            .Text("3136", ZaCertificates.Telephone(c.WorkNumber), 15)
            .Text("3138", ZaCertificates.Telephone(c.CellNumber), 15);
        Address(record, ["3144", "3145", "3146", "3147", "3148", "3149", "3150", "3151"], c.WorkAddress);
        record
            .Text("3160", c.EmployeeNumber, 25)
            .Number("3170", Date(c.From))
            .Number("3180", Date(c.To))
            .Number("3190", c.EtiIndicator == true ? Date(c.EtiFrom) : null)
            .Text("3195", irp5 ? YesNo(c.Voluntary) : null, 1)
            .Number("3200", Periods(c.PeriodsInYear))
            .Number("3210", Periods(c.PeriodsWorked))
            .Text("3220", irp5 ? YesNo(c.FixedRate) : null, 1);
        Address(record, ["3211", "3212", "3213", "3214", "3215", "3216", "3217", "3285"], c.Residential);
        record
            .Text("3279", "N", 1)
            .Number("3288", ((int)c.PostalKind + 1).ToString(CultureInfo.InvariantCulture));
        if (c.PostalKind == ZaPostalKind.PoBox && c.Postal is { } box)
        {
            record
                .Text("3249", box.BoxKind == ZaBoxKind.PrivateBag ? "PRIVATE BAG" : "PO BOX", 12)
                .Text("3262", box.BoxNumber, 8)
                .Text("3253", box.PostOffice, 22)
                .Text("3254", ZaCertificates.PostalCode(box), 10)
                .Text("3286", box.Country, 2);
        }
        else if (c.PostalKind == ZaPostalKind.Street && c.Postal is { } street)
        {
            Address(record, ["3255", "3256", "3257", "3258", "3259", "3260", "3261", "3287"], street);
        }

        foreach (ZaCertificateDirective directive in c.Directives.Take(5))
        {
            record.Text("3230", directive.Number.Trim().PadLeft(15, '0'), 15);

            // A lump sum directive is one group of issue date, income source code and amount; a fixed-rate directive is its number alone.
            if (directive.SourceCode != null)
            {
                record
                    .Number("3231", Date(directive.IssuedOn))
                    .Number("3232", directive.SourceCode)
                    .Number("3233", Whole(directive.Amount));
            }
        }

        record.Number("3240", ((int)c.BankAccountType).ToString(CultureInfo.InvariantCulture));
        if (c.BankAccountType != ZaBankAccountType.NotElectronic)
        {
            record
                .Text("3241", ZaCertificates.Digits(c.BankAccountNumber), 16)
                .Number("3242", ZaCertificates.Digits(c.BranchCode))
                .Text("3243", c.BankName, 50)
                .Text("3245", c.AccountHolder, 49)
                .Number("3246", ((int)c.HolderRelationship).ToString(CultureInfo.InvariantCulture));
        }

        foreach (ZaCertificateAmount amount in c.Income)
        {
            record.Amount(amount.Code, amount.Amount);
        }

        record.Amount(ZaIrp5Codes.GrossNonTaxable, c.GrossNonTaxable).Amount(ZaIrp5Codes.GrossTaxable, c.GrossTaxable);
        foreach (ZaCertificateAmount amount in c.Deductions)
        {
            record.Amount(amount.Code, amount.Amount);
        }

        if (c.Deductions.Count > 0)
        {
            record.Number(ZaIrp5Codes.TotalDeductions, Whole(c.TotalDeductions));
        }

        // Each tax amount SARS makes mandatory alongside another code is written even at nothing, as 0.00.
        bool paye = irp5 && c.Paye > 0m;
        bool severance = irp5 && (c.Severance > 0m || c.Income.Any(a => a.Code == ZaIrp5Codes.Severance));
        bool uif = hasUif || c.Uif > 0m;
        bool sdl = hasSdl || c.Sdl > 0m;
        record
            .Amount(ZaIrp5Codes.Paye, c.Paye, paye)
            .Amount(ZaIrp5Codes.SeveranceTax, c.Severance, severance)
            .Amount(ZaIrp5Codes.MedicalCredit, c.MedicalCredit, c.MedicalCredit > 0m || c.Deductions.Any(d => d.Code == ZaIrp5Codes.MedicalContributions))
            .Amount(ZaIrp5Codes.EtiTotal, c.EtiTotal, c.EtiIndicator == true)
            .Amount(ZaIrp5Codes.AdditionalMedicalCredit, c.AdditionalMedicalCredit)
            .Amount(ZaIrp5Codes.Uif, c.Uif, uif)
            .Amount(ZaIrp5Codes.Sdl, c.Sdl, sdl)
            .Amount(ZaIrp5Codes.TotalTax, c.TotalTax, paye || severance || uif || sdl)
            .Number(ZaIrp5Codes.ReasonNoTax, irp5 ? null : c.ReasonNoTax);

        if (c.EtiIndicator == true)
        {
            foreach (ZaEtiCertificateMonth month in c.EtiMonths)
            {
                record
                    .Text("7006", month.Month, 2)
                    .Number("7005", month.Cycle.ToString(CultureInfo.InvariantCulture))
                    .Number("7007", Periods(month.Hours))
                    .Amount("7002", month.Remuneration, true)
                    .Amount("7003", month.MinimumWage, true)
                    .Amount("7008", month.WagePaid, true)
                    .Amount("7004", month.Eti, true);
            }
        }

        return record.End();
    }

    private static void Address(Record record, string[] codes, ZaAddress address) =>
        record
            .Text(codes[0], address.Unit, 8)
            .Text(codes[1], address.Complex, 26)
            .Text(codes[2], address.StreetNumber, 8)
            .Text(codes[3], address.Street, 26)
            .Text(codes[4], address.Suburb, 33)
            .Text(codes[5], address.City, 21)
            .Text(codes[6], ZaCertificates.PostalCode(address), 10)
            .Text(codes[7], address.Country, 2);

    private static bool HasSdl(ZaPayrollSetup setup) => setup.SdlRegistered && !string.IsNullOrWhiteSpace(setup.SdlReference);

    private static bool HasUif(ZaPayrollSetup setup) => !string.IsNullOrWhiteSpace(setup.UifReference);

    private static string YesNo(bool value) => value ? "Y" : "N";

    private static string? Date(DateTime? date) => date?.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Periods(decimal value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

    private static string Whole(decimal value) => Math.Floor(value).ToString("0", CultureInfo.InvariantCulture);

    // SARS refuses brackets, back slashes and pipes in an email address.
    private static string? Email(string? email) =>
        email == null ? null : new string(email.Where(ch => ch is not ('(' or ')' or '\\' or '|')).ToArray());

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // SARS's alpha fields, and first names, hold only letters, accented ones included, dashes, spaces and apostrophes.
    private static bool IsAlpha(char ch) => char.IsLetter(ch) || ch is '-' or ' ' or '\'';

    // A person's surname is SARS's free text without digits.
    private static bool IsSurname(char ch) => IsAlpha(ch) || "_\\/?@&$!#+=;:().".Contains(ch);

    /// <summary>One record of code and value pairs, leaving out every empty value and ending in 9999.</summary>
    private sealed class Record
    {
        private readonly List<string> _parts = [];

        /// <summary>A numeric value, written without quotes.</summary>
        public Record Number(string code, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                _parts.Add(code);
                _parts.Add(value);
            }

            return this;
        }

        /// <summary>A text value, written in double quotes, with what SARS refuses taken out and cut to the field's length.</summary>
        public Record Text(string code, string? value, int length)
        {
            string clean = Clean(value);
            if (clean.Length > length)
            {
                clean = clean[..length].TrimEnd();
            }

            return clean.Length == 0 ? this : Number(code, "\"" + clean + "\"");
        }

        /// <summary>A name, written like <see cref="Text"/> with each character the field may not hold turned into a space.</summary>
        public Record Name(string code, string? value, int length, Func<char, bool> allowed)
        {
            string kept = new(Clean(value).Select(ch => allowed(ch) ? ch : ' ').ToArray());
            return Text(code, string.Join(' ', kept.Split(' ', StringSplitOptions.RemoveEmptyEntries)), length);
        }

        /// <summary>An amount, in cents for the codes SARS keeps cents for and in whole rand rounded down for the rest; left out at nothing unless <paramref name="always"/>.</summary>
        public Record Amount(string code, decimal value, bool always = false)
        {
            if ((value == 0m && !always) || value < 0m)
            {
                return this;
            }

            return Number(code, ZaIrp5Codes.IsCentsCode(code) ? value.ToString("0.00", CultureInfo.InvariantCulture) : Whole(value));
        }

        public string End() => string.Join(",", _parts.Append("9999"));

        // Values may hold no comma, pipe or double quote, nor start with a space, and only what Latin-1 can carry, so other letters lose their accent.
        private static string Clean(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var clean = new StringBuilder();
            foreach (char ch in value.Normalize(NormalizationForm.FormC).Replace('\u2018', '\'').Replace('\u2019', '\''))
            {
                if (ch is ',' or '|' or '"')
                {
                    continue;
                }

                if (char.IsControl(ch))
                {
                    clean.Append(' ');
                }
                else if (ch <= '\u00FF')
                {
                    clean.Append(ch);
                }
                else
                {
                    clean.Append(ch.ToString().Normalize(NormalizationForm.FormD).Where(c => c <= '\u007F').ToArray());
                }
            }

            return clean.ToString().Trim();
        }
    }
}

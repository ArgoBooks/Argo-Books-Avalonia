namespace ArgoBooks.Core.Services.Tds;

/// <summary>The quarterly statements of tax deducted or collected at source that share Protean's text layout, numbered as the Income-tax Rules 2026 number them.</summary>
public enum TdsForm
{
    /// <summary>Tax deducted from salaries (was Form 24Q).</summary>
    Form138 = 138,

    /// <summary>Tax deducted from payments to residents other than salary (was Form 26Q).</summary>
    Form140 = 140,

    /// <summary>Tax collected at source on sales (was Form 27EQ).</summary>
    Form143 = 143,
}

/// <summary>A quarter of the Indian tax year, which runs from 1 April to 31 March.</summary>
public enum TdsQuarter
{
    /// <summary>April to June.</summary>
    Q1 = 1,

    /// <summary>July to September.</summary>
    Q2 = 2,

    /// <summary>October to December.</summary>
    Q3 = 3,

    /// <summary>January to March.</summary>
    Q4 = 4,
}

/// <summary>The kinds of deductor in Annexure 4 of Protean's file formats that are not government bodies, with the letter the file writes.</summary>
public enum TdsDeductorType
{
    Company = 'K',
    BranchOfCompany = 'M',
    AssociationOfPersons = 'P',
    Trust = 'T',
    ArtificialJuridicalPerson = 'J',
    BodyOfIndividuals = 'B',

    /// <summary>An individual or Hindu undivided family, which includes a sole proprietor's business.</summary>
    IndividualOrHuf = 'Q',

    /// <summary>A firm, which includes a limited liability partnership.</summary>
    Firm = 'F',
}

/// <summary>The minor head printed on the challan the tax was paid with (Annexure 7).</summary>
public enum TdsMinorHead
{
    AdvanceTax = 100,

    /// <summary>Tax the deductor paid on its own, which is every ordinary monthly deposit.</summary>
    PayableByTaxpayer = 200,

    /// <summary>Tax the Income Tax Department demanded on assessment.</summary>
    RegularAssessment = 400,
}

/// <summary>The kind of buyer a Form 143 collectee is (Annexure 8).</summary>
public enum TdsCollecteeCode
{
    Company = 1,
    Individual = 2,
    HinduUndividedFamily = 3,
    AssociationOfPersons = 4,
    AssociationOfCompanies = 5,
    CooperativeSociety = 6,
    Firm = 7,
    BodyOfIndividuals = 8,
    ArtificialJuridicalPerson = 9,
    Others = 10,
}

/// <summary>A postal address split the way the file's address fields are.</summary>
/// <param name="Lines">Up to five lines of at most 25 characters: flat or door, post office, road, area and district.</param>
/// <param name="StateCode">The state's two-digit code from Annexure 1 of the file formats, which is not the GST state code.</param>
/// <param name="Pin">The six-digit PIN code.</param>
public sealed record TdsAddress(IReadOnlyList<string> Lines, string StateCode, string Pin)
{
    public const int LineLength = 25;

    /// <summary>An address from the free text the app keeps: the street packed into the first four lines at its commas, and the city as the district.</summary>
    public static TdsAddress From(string? street, string? city, string? region, string? pin)
    {
        var lines = Pack(street, 4);
        if (!string.IsNullOrWhiteSpace(city))
        {
            while (lines.Count < 4)
            {
                lines.Add("");
            }

            lines.Add(TdsText.Clean(city, LineLength));
        }

        return new TdsAddress(lines, TdsStateCodes.ForRegion(region) ?? "", TdsText.Digits(pin));
    }

    private static List<string> Pack(string? street, int maxLines)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var part in (street ?? "").Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = ", ";
            foreach (var word in TdsText.Clean(part, int.MaxValue).Split(' ', StringSplitOptions.RemoveEmptyEntries)
                         .SelectMany(w => w.Chunk(LineLength).Select(c => new string(c))))
            {
                var joined = current.Length == 0 ? word : current + separator + word;
                if (joined.Length <= LineLength)
                {
                    current = joined;
                }
                else
                {
                    lines.Add(current);
                    current = word;
                }

                separator = " ";
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        return lines.Take(maxLines).ToList();
    }
}

/// <summary>Who deducts or collects the tax: the business, as its TAN is registered.</summary>
public sealed record TdsDeductor
{
    public required string Tan { get; init; }

    /// <summary>The business's PAN, which for a sole proprietor is the owner's.</summary>
    public required string Pan { get; init; }

    /// <summary>The name exactly as the TAN is registered, since the validation utility checks it against the challan file.</summary>
    public required string Name { get; init; }

    public required TdsAddress Address { get; init; }

    public string? Email { get; init; }

    public required string Phone { get; init; }

    public required TdsDeductorType Type { get; init; }

    public string? Gstin { get; init; }
}

/// <summary>The person responsible for deducting the tax, such as the proprietor, a partner or a director.</summary>
public sealed record TdsResponsiblePerson
{
    public required string Name { get; init; }

    public required string Designation { get; init; }

    public required string Pan { get; init; }

    public required TdsAddress Address { get; init; }

    public string? Email { get; init; }

    public required string Phone { get; init; }
}

/// <summary>One payment of the tax to the government, with the deductees whose tax it carried.</summary>
public sealed record TdsChallan
{
    /// <summary>Whether no tax was paid, which a statement whose every deductee was under a limit or exempt reports.</summary>
    public bool IsNil { get; init; }

    /// <summary>The tax part of the payment, in whole rupees.</summary>
    public decimal Tax { get; init; }

    /// <summary>The interest part, in whole rupees.</summary>
    public decimal Interest { get; init; }

    /// <summary>The late-filing fee part, in whole rupees.</summary>
    public decimal Fee { get; init; }

    /// <summary>The penalty or other part, in whole rupees.</summary>
    public decimal Others { get; init; }

    /// <summary>The seven-digit BSR code of the bank branch that received the payment.</summary>
    public string? BsrCode { get; init; }

    /// <summary>The challan's serial number, up to five digits.</summary>
    public string? SerialNumber { get; init; }

    public DateOnly? PaidOn { get; init; }

    public TdsMinorHead MinorHead { get; init; } = TdsMinorHead.PayableByTaxpayer;

    public required IReadOnlyList<TdsDeductee> Deductees { get; init; }

    public decimal Total => Tax + Interest + Fee + Others;
}

/// <summary>One amount paid or credited to a deductee (a sale, for a Form 143 collectee) and the tax taken from it.</summary>
public sealed record TdsDeductee
{
    /// <summary>The deductee's PAN, or one of the words the file takes in its place such as PANNOTAVBL.</summary>
    public required string Pan { get; init; }

    public required string Name { get; init; }

    /// <summary>The four-digit section or collection code from Annexure 2 of the form's file format, such as 1023 for contract work paid to an individual.</summary>
    public required string SectionCode { get; init; }

    /// <summary>The date the amount was paid or credited, or for Form 143 received.</summary>
    public required DateOnly PaidOn { get; init; }

    public required decimal Amount { get; init; }

    /// <summary>The tax deducted or collected, which the file reports as both deducted and deposited.</summary>
    public decimal Tax { get; init; }

    public DateOnly? DeductedOn { get; init; }

    /// <summary>The rate in percent, which Forms 140 and 143 report.</summary>
    public decimal? Rate { get; init; }

    /// <summary>The letter from Annexure 6 of the form's file format explaining a lower, higher or no deduction.</summary>
    public char? Remark { get; init; }

    /// <summary>The number of the section 395 certificate behind remark A.</summary>
    public string? CertificateNumber { get; init; }

    /// <summary>The 26-character number of the deductee's Form 121 declaration, which Form 140 reports.</summary>
    public string? Form121Number { get; init; }

    /// <summary>Who the buyer is, which Form 143 reports.</summary>
    public TdsCollectee? Collectee { get; init; }
}

/// <summary>The Form 143 details of a buyer that tax was collected from.</summary>
/// <param name="Code">The kind of buyer.</param>
/// <param name="NonResident">Whether the buyer is not resident in India.</param>
/// <param name="PermanentEstablishment">Whether a non-resident buyer has a permanent establishment in India.</param>
/// <param name="OptedOutOfSection202">Whether the buyer opted out of the tax regime under section 202(1).</param>
/// <param name="TdsDeducted">With remark F, whether the payment was liable to TDS under section 394(5) and it was deducted.</param>
/// <param name="TdsChallanNumber">With remark F, the challan that TDS was paid with.</param>
/// <param name="TdsPaidOn">With remark F, the date that TDS was paid.</param>
public sealed record TdsCollectee(
    TdsCollecteeCode Code,
    bool NonResident = false,
    bool? PermanentEstablishment = null,
    bool OptedOutOfSection202 = false,
    bool? TdsDeducted = null,
    string? TdsChallanNumber = null,
    DateOnly? TdsPaidOn = null);

/// <summary>A quarter's statement for one form: who deducted, and each challan with its deductees.</summary>
public sealed record TdsStatement
{
    public required TdsForm Form { get; init; }

    /// <summary>The calendar year the tax year starts in, 2026 for 2026-27.</summary>
    public required int TaxYear { get; init; }

    public required TdsQuarter Quarter { get; init; }

    public required TdsDeductor Deductor { get; init; }

    public required TdsResponsiblePerson ResponsiblePerson { get; init; }

    /// <summary>The 15-digit token of the last regular statement of this form filed for an earlier quarter, or null when none was.</summary>
    public string? PreviousToken { get; init; }

    public required IReadOnlyList<TdsChallan> Challans { get; init; }
}

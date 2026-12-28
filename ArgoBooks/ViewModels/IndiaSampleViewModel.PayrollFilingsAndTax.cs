using System.Collections.ObjectModel;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One office's card in "Record what you paid": what is owed, and either the boxes to record it or what was recorded.</summary>
public sealed class IndiaPayDueCard
{
    public required string Title { get; init; }

    public required string AmountText { get; init; }

    public required string StatusText { get; init; }

    public string Breakdown { get; init; } = "";

    public bool HasBreakdown => Breakdown.Length > 0;

    public bool IsRecorded { get; init; }

    /// <summary>The upload file's button, such as "Download ECR file", or empty for an office that takes no file.</summary>
    public string FileButton { get; init; } = "";

    public bool HasFileButton => FileButton.Length > 0;

    /// <summary>What the office's receipt is called, such as "TRRN", or empty when there is nothing to record yet.</summary>
    public string ReferenceLabel { get; init; } = "";

    public bool CanRecord => !IsRecorded && ReferenceLabel.Length > 0;
}

/// <summary>A month of the Payroll filings window: the PF and ESI files for it.</summary>
public sealed class IndiaFilingMonth
{
    public required string Month { get; init; }

    public required string PfText { get; init; }

    public required string EsiText { get; init; }

    public bool IsReady { get; init; }

    public bool IsFiled => !IsReady;
}

/// <summary>A row of a quarterly TDS return table: Form 138 for salaries or Form 140 for supplier payments.</summary>
public sealed class IndiaQuarterlyTdsRow
{
    public required string Quarter { get; init; }

    public required string Due { get; init; }

    public string Paid { get; init; } = "";

    public string Taken { get; init; } = "";

    public string Deposited { get; init; } = "";

    public string Payments { get; init; } = "";

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public string StatusDetail { get; init; } = "";

    public bool HasStatusDetail => StatusDetail.Length > 0;

    public bool IsReady { get; init; }
}

/// <summary>A yearly return or statement on the Payroll filings window's Yearly tab.</summary>
public sealed class IndiaYearlyFiling
{
    public required string Title { get; init; }

    public required string Detail { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public bool CanMarkFiled { get; init; }
}

/// <summary>A line of an amount list such as the final settlement, where a total is set apart and a deduction is greyed.</summary>
public sealed class IndiaAmountLine
{
    public required string Name { get; init; }

    public required string Amount { get; init; }

    public bool IsTotal { get; init; }

    public bool IsDeduction { get; init; }

    public bool IsPlain => !IsTotal && !IsDeduction;
}

/// <summary>An employee's line on the Bonus tab.</summary>
public sealed class IndiaBonusRow
{
    public required string Employee { get; init; }

    public required string CanGetIt { get; init; }

    public required string Wages { get; init; }

    public required string Bonus { get; init; }

    public bool IsEligible { get; init; }
}

/// <summary>An employee's line on the Gratuity tab: what they would get if they left on the day shown.</summary>
public sealed class IndiaGratuityRow
{
    public required string Employee { get; init; }

    public required string Joined { get; init; }

    public required string Service { get; init; }

    public string CountsAs { get; init; } = "";

    public bool HasCountsAs => CountsAs.Length > 0;

    public string CodeWages { get; init; } = "";

    public string Gratuity { get; init; } = "";

    /// <summary>Why nothing is due yet, such as "Not yet: needs 5 years", in place of the two amounts.</summary>
    public string NotYet { get; init; } = "";

    public bool IsDue => NotYet.Length == 0;
}

/// <summary>A bill on the TDS window's Deducted tab.</summary>
public sealed class IndiaTdsDeduction
{
    public required string Date { get; init; }

    public required string Supplier { get; init; }

    public required string Pan { get; init; }

    public required string For { get; init; }

    public required string Bill { get; init; }

    public required string Tds { get; init; }

    public required string PaidToGovernment { get; init; }

    public string PaidNote { get; init; } = "";

    public bool HasPaidNote => PaidNote.Length > 0;
}

/// <summary>A month on the TDS window's Deposits tab.</summary>
public sealed class IndiaTdsDeposit
{
    public required string Month { get; init; }

    public required string Tds { get; init; }

    public string Due { get; init; } = "";

    public string PaidOn { get; init; } = "";

    public string Bsr { get; init; } = "";

    public string Challan { get; init; } = "";

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }
}

/// <summary>A supplier's quarterly TDS certificate on the TDS window's Certificates tab.</summary>
public sealed class IndiaTdsCertificate
{
    public required string Quarter { get; init; }

    public required string Supplier { get; init; }

    public required string Tds { get; init; }

    public required string ReadyOn { get; init; }

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }
}

/// <summary>A sale on the TDS window's TCS tab.</summary>
public sealed class IndiaTcsSale
{
    public required string Date { get; init; }

    public required string Customer { get; init; }

    public required string Pan { get; init; }

    public required string Goods { get; init; }

    public required string Sale { get; init; }

    public required string Tcs { get; init; }

    public required string PaidToGovernment { get; init; }
}

/// <summary>A line of the Tax Return Summary for India, with the year so far and a full-year estimate beside it.</summary>
public sealed class IndiaIncomeTaxLine
{
    public string Number { get; init; } = "";

    public required string Name { get; init; }

    public string Detail { get; init; } = "";

    public bool HasDetail => Detail.Length > 0;

    public string SoFar { get; init; } = "";

    public string FullYear { get; init; } = "";

    public bool IsTotal { get; init; }

    public bool IsPending { get; init; }
}

/// <summary>A titled block of the Tax Return Summary for India, such as business income or the tax itself.</summary>
public sealed class IndiaIncomeTaxSection
{
    public required string Title { get; init; }

    /// <summary>The headings over the two amount columns, empty when the block has one column.</summary>
    public string SoFarHeading { get; init; } = "";

    public string FullYearHeading { get; init; } = "";

    public bool HasHeadings => SoFarHeading.Length > 0;

    /// <summary>Shows the tax regime choice beside the title, for the tax block.</summary>
    public bool ShowsRegime { get; init; }

    public List<IndiaIncomeTaxLine> Lines { get; init; } = [];
}

/// <summary>An instalment on the Advance tax tab.</summary>
public sealed class IndiaAdvanceTaxRow
{
    public required string Due { get; init; }

    public required string PayByThen { get; init; }

    public required string Paid { get; init; }

    public required string StillToPay { get; init; }
}

public partial class IndiaSampleViewModel
{
    #region PayrollFilingsAndTax: P7 to P11, T1 to T3, I1 and I2

    partial void FillPayrollFilingsAndTax()
    {
        FillPayDues();
        FillPayrollFilings();
        FillFinalSettlement();
        FillBonusAndGratuity();
        FillTds();
        FillIncomeTax();
    }

    #endregion

    #region P7 Payslips

    /// <summary>Vikas More's December payslip: one day without pay, ESI covered, no income tax.</summary>
    public IndiaPayslip VikasPayslip() => new()
    {
        CompanyName = CompanyName,
        CompanyAddress = AddressLines,
        PeriodStart = new DateTime(2026, 12, 1),
        PeriodEnd = new DateTime(2026, 12, 31),
        PayDate = DecemberPayDate,
        EmployeeName = "Vikas More",
        Designation = "Fitter",
        FatherOrSpouseName = "Shankar More",
        DateJoined = new DateTime(2021, 8, 5),
        Uan = "100987654321",
        EsiNumber = "3412345678",
        Pan = "AMQPM4410C",
        BankAccount = "HDFC Bank ···4521",
        DaysInMonth = 31,
        DaysPaid = 30,
        DaysWithoutPay = 1,
        OvertimeHours = 0,
        Earnings =
        [
            new("Basic".Translate(), 10_645m, 98_645m, 11_000m),
            new("House rent allowance".Translate(), 4_258m, 39_458m, 4_400m),
            new("Special allowance".Translate(), 6_387m, 59_187m, 6_600m),
        ],
        Deductions =
        [
            new("Provident Fund".Translate(), 2_044m, 18_940m),
            new("ESI".Translate(), 128m, 1_184m),
            new("Professional Tax".Translate(), 200m, 1_800m),
            new("Labour Welfare Fund".Translate(), 25m, 50m),
            new("Income tax (TDS)".Translate(), 0m, 0m),
        ],
        EmployerCosts =
        [
            new("PF pension".Translate(), 1_419m),
            new("PF".Translate(), 625m),
            new("EDLI".Translate(), 85m),
            new("ESI".Translate(), 554m),
            new("LWF".Translate(), 75m),
        ],
        TaxYear = "2026-27",
        RateEdition = "IN-2026-27",
    };

    /// <summary>Priya Kulkarni's December payslip, which adds the line on her income tax for the year.</summary>
    public IndiaPayslip PriyaPayslip() => new()
    {
        CompanyName = CompanyName,
        CompanyAddress = AddressLines,
        PeriodStart = new DateTime(2026, 12, 1),
        PeriodEnd = new DateTime(2026, 12, 31),
        PayDate = DecemberPayDate,
        EmployeeName = "Priya Kulkarni",
        Designation = "Interior designer",
        FatherOrSpouseName = "Suresh Kulkarni",
        DateJoined = new DateTime(2024, 7, 15),
        Uan = "101234567890",
        Pan = "BQKPK7723L",
        BankAccount = "HDFC Bank ···6789",
        DaysInMonth = 31,
        DaysPaid = 31,
        Earnings =
        [
            new("Basic".Translate(), 62_500m, 5_62_500m, 62_500m),
            new("House rent allowance".Translate(), 25_000m, 2_25_000m, 25_000m),
            new("Special allowance".Translate(), 37_500m, 3_37_500m, 37_500m),
        ],
        Deductions =
        [
            new("Provident Fund".Translate(), 3_000m, 27_000m),
            new("Professional Tax".Translate(), 200m, 1_800m),
            new("Labour Welfare Fund".Translate(), 25m, 50m),
            new("Income tax (TDS)".Translate(), 8_125m, 73_125m),
        ],
        EmployerCosts =
        [
            new("PF".Translate(), 3_000m),
            new("EDLI".Translate(), 125m),
            new("LWF".Translate(), 75m),
        ],
        TaxYear = "2026-27",
        TaxForYear = 97_500m,
        TaxTakenSoFar = 73_125m,
        RateEdition = "IN-2026-27",
    };

    #endregion

    #region P8 Record what you paid

    [ObservableProperty]
    private bool _isPayDuesOpen;

    public ObservableCollection<IndiaPayDueCard> PayDueCards { get; } = [];

    [RelayCommand]
    private void ClosePayDues() => IsPayDuesOpen = false;

    private void FillPayDues()
    {
        var december = "December 2026".Translate();
        PayDueCards.Add(new IndiaPayDueCard
        {
            Title = "EPFO · Provident Fund · {0}".TranslateFormat(december),
            AmountText = Rupees(26_608m),
            StatusText = "Due {0}".TranslateFormat("15 January 2027"),
            Breakdown = "PF {0} · Admin {1} · Pension {2} · EDLI {3}".TranslateFormat(
                Amount(DecemberPayRunTotal.Pf + EmployerPf), Amount(EmployerPfAdmin), Amount(EmployerPension), Amount(EmployerEdli)),
            FileButton = "Download ECR file".Translate(),
            ReferenceLabel = "TRRN".Translate(),
        });
        PayDueCards.Add(new IndiaPayDueCard
        {
            Title = "ESIC · ESI · {0}".TranslateFormat(december),
            AmountText = Rupees(2_260m),
            StatusText = "Due {0}".TranslateFormat("15 January 2027"),
            Breakdown = "Employees {0} · Your share {1}".TranslateFormat(Amount(DecemberPayRunTotal.Esi), Amount(EmployerEsi)),
            FileButton = "Download contribution file".Translate(),
            ReferenceLabel = "Challan no.".Translate(),
        });
        PayDueCards.Add(new IndiaPayDueCard
        {
            Title = "Income Tax · TDS on salaries · {0}".TranslateFormat(december),
            AmountText = Rupees(DecemberPayRunTotal.Tds),
            StatusText = "Paid {0} · BSR {1} · Challan {2}".TranslateFormat("06-01-2027", "0510308", "00412"),
            IsRecorded = true,
        });
        PayDueCards.Add(new IndiaPayDueCard
        {
            Title = "Labour Welfare Fund · Maharashtra · {0}".TranslateFormat("July–December 2026".Translate()),
            AmountText = Rupees(500m),
            StatusText = "Paid {0} · Receipt {1}".TranslateFormat("12-01-2027", "MLWB2601120457"),
            IsRecorded = true,
        });
        // The return covers the whole year, so the card shows the year's figure with what pay has taken so far beneath it.
        PayDueCards.Add(new IndiaPayDueCard
        {
            Title = "Professional Tax · Maharashtra · {0}".TranslateFormat("2026-27"),
            AmountText = Rupees(9_500m),
            StatusText = "Due with the yearly return by {0}".TranslateFormat("15 March 2027"),
            Breakdown = "Taken so far {0} · Still to take {1}".TranslateFormat(Amount(7_200m), Amount(2_300m)),
        });
    }

    #endregion

    #region P9 Payroll filings

    [ObservableProperty]
    private bool _isPayrollFilingsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilingsMonthlyTab), nameof(IsFilingsQuarterlyTab), nameof(IsFilingsYearlyTab))]
    private int _payrollFilingsTab;

    public bool IsFilingsMonthlyTab => PayrollFilingsTab == 0;

    public bool IsFilingsQuarterlyTab => PayrollFilingsTab == 1;

    public bool IsFilingsYearlyTab => PayrollFilingsTab == 2;

    public IReadOnlyList<string> TaxYears { get; } = ["2026-27", "2025-26"];

    [ObservableProperty]
    private string _payrollTaxYear = "2026-27";

    public ObservableCollection<IndiaFilingMonth> FilingMonths { get; } = [];

    [ObservableProperty]
    private bool _isEcrPreviewOpen = true;

    [ObservableProperty]
    private bool _isEsiPreviewOpen;

    public IReadOnlyList<string> EcrPreview { get; } =
    [
        "100512783460#~#Rahul Patil#~#52000#~#25000#~#0#~#25000#~#3000#~#0#~#3000#~#0#~#0",
        "101234567890#~#Priya Kulkarni#~#125000#~#25000#~#0#~#25000#~#3000#~#0#~#3000#~#0#~#0",
        "101876543210#~#Sneha Joshi#~#19500#~#15500#~#15500#~#15500#~#1860#~#1291#~#569#~#0#~#0",
        "100765432981#~#Amit Shinde#~#18715#~#12400#~#12400#~#12400#~#1488#~#1033#~#455#~#0#~#0",
        "100987654321#~#Vikas More#~#21290#~#17032#~#17032#~#17032#~#2044#~#1419#~#625#~#1#~#0",
        "101998877665#~#Meena Gaikwad#~#14000#~#11500#~#11500#~#11500#~#1380#~#958#~#422#~#0#~#0",
    ];

    public IReadOnlyList<string> EsiPreview { get; } =
    [
        "3415678901,Sneha Joshi,31,15500,,",
        "3412233445,Amit Shinde,31,12400,,",
        "3412345678,Vikas More,30,17032,,",
        "3419988776,Meena Gaikwad,31,11500,,",
    ];

    public string PfHowToFile { get; } =
        "On the EPFO employer portal, open Payments › ECR Upload, choose wage month {0}, upload the file, then pay the challan it makes. Enter the TRRN here."
            .TranslateFormat("12/2026");

    public ObservableCollection<IndiaQuarterlyTdsRow> SalaryTdsQuarters { get; } = [];

    public ObservableCollection<IndiaYearlyFiling> YearlyFilings { get; } = [];

    [RelayCommand]
    private void ClosePayrollFilings() => IsPayrollFilingsOpen = false;

    [RelayCommand]
    private void ToggleEcrPreview() => IsEcrPreviewOpen = !IsEcrPreviewOpen;

    [RelayCommand]
    private void ToggleEsiPreview() => IsEsiPreviewOpen = !IsEsiPreviewOpen;

    private void FillPayrollFilings()
    {
        FilingMonths.Add(new IndiaFilingMonth
        {
            Month = "December 2026".Translate(),
            PfText = "ECR ready · due {0}".TranslateFormat("15 Jan"),
            EsiText = "Contribution file ready · due {0}".TranslateFormat("15 Jan"),
            IsReady = true,
        });
        FilingMonths.Add(new IndiaFilingMonth
        {
            Month = "November 2026".Translate(),
            PfText = "Filed {0} · TRRN {1}".TranslateFormat("12-12-2026", "2051312000123"),
            EsiText = "Filed {0} · Challan {1}".TranslateFormat("12-12-2026", "2614532"),
        });
        FilingMonths.Add(new IndiaFilingMonth
        {
            Month = "October 2026".Translate(),
            PfText = "Filed {0}".TranslateFormat("13-11-2026"),
            EsiText = "Filed {0}".TranslateFormat("13-11-2026"),
        });

        // A normal month's salaries come to ₹2,50,500 and December's to ₹2,50,505, with Priya's ₹8,125 of tax taken each month.
        var quarter = Amount(3 * 8_125m);
        SalaryTdsQuarters.Add(new IndiaQuarterlyTdsRow
        {
            Quarter = "Apr–Jun".Translate(), Due = "31-07-2026", Paid = Amount(7_51_500m), Taken = quarter, Deposited = quarter,
            Status = "Filed {0}".TranslateFormat("28-07-2026"), Tone = IndiaTone.Good, StatusDetail = "Token {0}".TranslateFormat("482915630741206"),
        });
        SalaryTdsQuarters.Add(new IndiaQuarterlyTdsRow
        {
            Quarter = "Jul–Sep".Translate(), Due = "31-10-2026", Paid = Amount(7_51_500m), Taken = quarter, Deposited = quarter,
            Status = "Filed {0}".TranslateFormat("27-10-2026"), Tone = IndiaTone.Good, StatusDetail = "Token {0}".TranslateFormat("482915630988314"),
        });
        SalaryTdsQuarters.Add(new IndiaQuarterlyTdsRow
        {
            Quarter = "Oct–Dec".Translate(), Due = "31-01-2027", Paid = Amount(7_51_505m), Taken = quarter, Deposited = quarter,
            Status = "Ready".Translate(), Tone = IndiaTone.Info, IsReady = true,
        });
        SalaryTdsQuarters.Add(new IndiaQuarterlyTdsRow
        {
            Quarter = "Jan–Mar".Translate(), Due = "31-05-2027",
            Status = "Waiting for the format".Translate(), Tone = IndiaTone.Neutral,
        });

        YearlyFilings.Add(new IndiaYearlyFiling
        {
            Title = "Salary and tax statements (Form 130 Part B)".Translate(),
            Detail = "Ready after March's pay run".Translate(),
            Note = "Part A comes from TRACES after you file the January–March return. Download it there and give each employee both parts by {0}."
                .TranslateFormat("15 June 2027"),
            Status = "Open".Translate(),
        });
        YearlyFilings.Add(new IndiaYearlyFiling
        {
            Title = "Professional Tax return, Maharashtra (Form III)".Translate(),
            Detail = "Due {0} · {1}".TranslateFormat("15-03-2027", Rupees(9_500m)),
            Status = "Open".Translate(),
        });
        YearlyFilings.Add(new IndiaYearlyFiling
        {
            Title = "Labour Welfare Fund return, Maharashtra (Form A-1)".Translate(),
            Detail = "July–December · due {0} · {1}".TranslateFormat("31-01-2027", Rupees(500m)),
            Note = "January–June · filed {0}".TranslateFormat("28-07-2026"),
            Status = "Ready".Translate(),
            Tone = IndiaTone.Info,
            CanMarkFiled = true,
        });
    }

    #endregion

    #region P10 Final settlement

    [ObservableProperty]
    private bool _isFinalSettlementOpen;

    public string SettlementTitle { get; } = "Final settlement · {0}".TranslateFormat("Amit Shinde");

    [ObservableProperty]
    private DateTimeOffset? _lastWorkingDay = new DateTimeOffset(new DateTime(2027, 1, 15));

    public IReadOnlyList<string> LeavingReasons { get; } =
    [
        "Resigned".Translate(), "Dismissed".Translate(), "Retrenched".Translate(), "Retired".Translate(),
        "Contract ended".Translate(), "Death or disability".Translate(),
    ];

    [ObservableProperty]
    private string _leavingReason = "Resigned".Translate();

    public string SettlementPayBy { get; } = "Pay by {0}: final pay is due within 2 working days.".TranslateFormat("Monday 18 January 2027");

    public ObservableCollection<IndiaAmountLine> SettlementEarnings { get; } = [];

    public ObservableCollection<IndiaAmountLine> SettlementDeductions { get; } = [];

    public string SettlementAdvances { get; } = Amount(0m);

    public string SettlementNet { get; } = Amount(20_403m);

    public IReadOnlyList<string> SettlementAfterPaying { get; } =
    [
        "Mark his exit on the EPFO portal: date of exit {0}, reason \"{1}\".".TranslateFormat("15-01-2027", "Cessation (short service)"),
        "January's ESI file will show 15 days, \"Left service\", and his last working day.".Translate(),
        "His salary and tax statement for {0} comes with everyone's in June.".TranslateFormat("2026-27"),
    ];

    [RelayCommand]
    private void CloseFinalSettlement() => IsFinalSettlementOpen = false;

    private void FillFinalSettlement()
    {
        // Leave is paid at Code wages ÷ 26 a day, and the bonus counts the half of January he worked.
        SettlementEarnings.Add(new IndiaAmountLine { Name = "Pay for 1–15 January (15 of 31 days)".Translate(), Amount = Amount(8_710m) });
        SettlementEarnings.Add(new IndiaAmountLine { Name = "Leave not taken (6 days)".Translate(), Amount = Amount(2_862m) });
        SettlementEarnings.Add(new IndiaAmountLine { Name = "Bonus for {0} so far ({1})".TranslateFormat("2026-27", "8.33%"), Amount = Amount(9_796m) });
        SettlementEarnings.Add(new IndiaAmountLine { Name = "Gratuity: not due. He has 3 years 10 months; it needs 5.".Translate(), Amount = Amount(0m) });
        SettlementEarnings.Add(new IndiaAmountLine { Name = "Gross".Translate(), Amount = Amount(21_368m), IsTotal = true });

        SettlementDeductions.Add(new IndiaAmountLine { Name = "PF".Translate(), Amount = Amount(-720m), IsDeduction = true });
        SettlementDeductions.Add(new IndiaAmountLine { Name = "ESI".Translate(), Amount = Amount(-45m), IsDeduction = true });
        SettlementDeductions.Add(new IndiaAmountLine { Name = "Professional Tax (January)".Translate(), Amount = Amount(-200m), IsDeduction = true });
        SettlementDeductions.Add(new IndiaAmountLine { Name = "Income tax (TDS)".Translate(), Amount = Amount(0m), IsDeduction = true });
    }

    #endregion

    #region P11 Bonus and gratuity

    [ObservableProperty]
    private bool _isBonusGratuityOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBonusTab), nameof(IsGratuityTab))]
    private int _bonusGratuityTab;

    public bool IsBonusTab => BonusGratuityTab == 0;

    public bool IsGratuityTab => BonusGratuityTab == 1;

    [ObservableProperty]
    private string _bonusPercent = "8.33";

    public ObservableCollection<IndiaBonusRow> BonusRows { get; } = [];

    public string BonusTotal { get; } = Amount(38_084m);

    public ObservableCollection<IndiaGratuityRow> GratuityRows { get; } = [];

    public string GratuityTotal { get; } = Amount(2_30_769m);

    [RelayCommand]
    private void CloseBonusGratuity() => IsBonusGratuityOpen = false;

    private void FillBonusAndGratuity()
    {
        var over = "No: wages over {0}".TranslateFormat(RupeesWhole(21_000m));
        BonusRows.Add(new IndiaBonusRow { Employee = "Rahul Patil", CanGetIt = over, Wages = "–", Bonus = "–" });
        BonusRows.Add(new IndiaBonusRow { Employee = "Priya Kulkarni", CanGetIt = over, Wages = "–", Bonus = "–" });
        BonusRows.Add(new IndiaBonusRow { Employee = "Sneha Joshi", CanGetIt = "Yes".Translate(), Wages = Amount(1_21_050m), Bonus = Amount(10_083m), IsEligible = true });
        BonusRows.Add(new IndiaBonusRow
        {
            Employee = "Amit Shinde", CanGetIt = "Yes (paid in his final settlement)".Translate(), Wages = Amount(1_11_600m), Bonus = Amount(9_296m), IsEligible = true,
        });
        BonusRows.Add(new IndiaBonusRow { Employee = "Vikas More", CanGetIt = "Yes".Translate(), Wages = Amount(1_21_050m), Bonus = Amount(10_083m), IsEligible = true });
        BonusRows.Add(new IndiaBonusRow { Employee = "Meena Gaikwad", CanGetIt = "Yes".Translate(), Wages = Amount(1_03_500m), Bonus = Amount(8_622m), IsEligible = true });

        // Service runs to the end of 31 December, so someone who joined on the 1st of a month has whole months.
        GratuityRows.Add(new IndiaGratuityRow
        {
            Employee = "Rahul Patil", Joined = "01-06-2019", Service = "7 years 7 months".Translate(), CountsAs = "(counts as {0})".TranslateFormat(8),
            CodeWages = Amount(39_000m), Gratuity = Amount(1_80_000m),
        });
        GratuityRows.Add(new IndiaGratuityRow
        {
            Employee = "Vikas More", Joined = "05-08-2021", Service = "5 years 4 months".Translate(), CountsAs = "(counts as {0})".TranslateFormat(5),
            CodeWages = Amount(17_600m), Gratuity = Amount(50_769m),
        });
        GratuityRows.Add(new IndiaGratuityRow
        {
            Employee = "Amit Shinde", Joined = "10-03-2023", Service = "3 years 9 months".Translate(), NotYet = "Not yet: needs 5 years".Translate(),
        });
        GratuityRows.Add(new IndiaGratuityRow { Employee = "Priya Kulkarni", Joined = "15-07-2024", Service = "2 years 5 months".Translate(), NotYet = "Not yet".Translate() });
        GratuityRows.Add(new IndiaGratuityRow { Employee = "Sneha Joshi", Joined = "01-02-2025", Service = "1 year 11 months".Translate(), NotYet = "Not yet".Translate() });
        GratuityRows.Add(new IndiaGratuityRow { Employee = "Meena Gaikwad", Joined = "01-04-2026", Service = "9 months".Translate(), NotYet = "Not yet".Translate() });
    }

    #endregion

    #region T1 TDS on a bill, T2 TDS window, T3 TCS

    public string TdsBillSupplier => Suppliers[5].Name;

    public string TdsBillKind { get; } = "Contract work (was section 194C) · 1%, individual".Translate();

    public string TdsThisBill { get; } = Amount(38_000m);

    public string TdsThisBillLimit { get; } = "over {0}".TranslateFormat(RupeesWhole(30_000m));

    public string TdsThisYear { get; } = Amount(1_08_000m);

    public string TdsThisYearLimit { get; } = "over {0}".TranslateFormat(RupeesWhole(1_00_000m));

    public string TdsOnThisBill { get; } = Amount(380m);

    public string TdsOnEarlierBills { get; } = Amount(250m);

    public string TdsEarlierBillNote { get; } =
        "bill of {0} ({1}), now over the yearly limit".TranslateFormat("25-11-2026", RupeesWhole(25_000m));

    public string TdsToTake { get; } = Amount(ContractorBills[2].Tds);

    public string TdsPaySupplier { get; } = Amount(ContractorDecemberPaid);

    public string TdsDepositNote { get; } =
        "Pay the {0} to the government by {1}.".TranslateFormat(RupeesWhole(ContractorBills[2].Tds), "7 January 2027");

    [ObservableProperty]
    private bool _isTdsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTdsDeductedTab), nameof(IsTdsDepositsTab), nameof(IsTdsReturnsTab), nameof(IsTdsCertificatesTab), nameof(IsTcsTab))]
    private int _tdsTab;

    public bool IsTdsDeductedTab => TdsTab == 0;

    public bool IsTdsDepositsTab => TdsTab == 1;

    public bool IsTdsReturnsTab => TdsTab == 2;

    public bool IsTdsCertificatesTab => TdsTab == 3;

    public bool IsTcsTab => TdsTab == 4;

    /// <summary>The TCS tab is there only for a company that sells goods TCS applies to.</summary>
    [ObservableProperty]
    private bool _sellsTcsGoods;

    public string TdsTan => "TAN {0}".TranslateFormat(Tan);

    public IReadOnlyList<string> TdsQuarters { get; } = ["Apr–Jun".Translate(), "Jul–Sep".Translate(), "Oct–Dec".Translate(), "Jan–Mar".Translate()];

    [ObservableProperty]
    private string _tdsQuarter = "Oct–Dec".Translate();

    public ObservableCollection<IndiaTdsDeduction> TdsDeductions { get; } = [];

    public string TdsDeductedBills { get; } = Amount(1_08_000m);

    public string TdsDeductedTotal { get; } = Amount(1_080m);

    public ObservableCollection<IndiaTdsDeposit> TdsDeposits { get; } = [];

    public ObservableCollection<IndiaQuarterlyTdsRow> SupplierTdsQuarters { get; } = [];

    public ObservableCollection<IndiaTdsCertificate> TdsCertificates { get; } = [];

    public ObservableCollection<IndiaTcsSale> TcsSales { get; } = [];

    public string TcsFormLine { get; } = "Form 143 (was 27EQ) for {0}: due {1}.".TranslateFormat("Oct–Dec".Translate(), "15-01-2027");

    public string TcsReturnStatus { get; } = "Due today".Translate();

    public IndiaTone TcsReturnTone => IndiaTone.Warning;

    public string TcsInvoiceCustomer { get; } = "Shivneri Scrap Traders";

    public IReadOnlyList<IndiaAmountLine> TcsInvoiceTotals { get; } =
    [
        new() { Name = "Taxable value".Translate(), Amount = Amount(48_000m) },
        new() { Name = "CGST {0}".TranslateFormat("2.5%"), Amount = Amount(1_200m) },
        new() { Name = "SGST {0}".TranslateFormat("2.5%"), Amount = Amount(1_200m) },
        new() { Name = "TCS {0} ({1})".TranslateFormat("1%", "scrap".Translate()), Amount = Amount(504m) },
        new() { Name = "Total".Translate(), Amount = Amount(50_904m), IsTotal = true },
    ];

    [RelayCommand]
    private void CloseTds() => IsTdsOpen = false;

    private void FillTds()
    {
        var ganesh = Suppliers[5];
        var contract = "Contract work {0}".TranslateFormat("1%");
        TdsDeductions.Add(new IndiaTdsDeduction
        {
            Date = DocumentDate(ContractorBills[0].Date), Supplier = ganesh.Name, Pan = ganesh.Pan!, For = contract,
            Bill = Amount(ContractorBills[0].Amount), Tds = Amount(ContractorBills[0].Tds), PaidToGovernment = "06-11-2026",
        });
        TdsDeductions.Add(new IndiaTdsDeduction
        {
            Date = DocumentDate(ContractorBills[1].Date), Supplier = ganesh.Name, Pan = ganesh.Pan!, For = contract,
            Bill = Amount(ContractorBills[1].Amount), Tds = Amount(ContractorBills[1].Tds), PaidToGovernment = "Under the limit".Translate(),
            PaidNote = "{0} taken on {1}".TranslateFormat(RupeesWhole(250m), "22-12"),
        });
        TdsDeductions.Add(new IndiaTdsDeduction
        {
            Date = DocumentDate(ContractorBills[2].Date), Supplier = ganesh.Name, Pan = ganesh.Pan!, For = contract,
            Bill = Amount(ContractorBills[2].Amount), Tds = Amount(ContractorBills[2].Tds), PaidToGovernment = "06-01-2027",
        });

        TdsDeposits.Add(new IndiaTdsDeposit
        {
            Month = "December 2026".Translate(), Tds = Amount(630m), Due = "07-01-2027", PaidOn = "06-01-2027", Bsr = "0510308", Challan = "00413",
            Status = "Paid".Translate(), Tone = IndiaTone.Good,
        });
        TdsDeposits.Add(new IndiaTdsDeposit { Month = "November 2026".Translate(), Tds = Amount(0m), Status = "Nothing taken".Translate() });
        TdsDeposits.Add(new IndiaTdsDeposit
        {
            Month = "October 2026".Translate(), Tds = Amount(450m), Due = "07-11-2026", PaidOn = "06-11-2026", Bsr = "0510308", Challan = "00287",
            Status = "Paid".Translate(), Tone = IndiaTone.Good,
        });

        var none = "Nothing taken: no return needed".Translate();
        SupplierTdsQuarters.Add(new IndiaQuarterlyTdsRow { Quarter = "Apr–Jun".Translate(), Due = "31-07-2026", Payments = "0", Taken = Amount(0m), Status = none });
        SupplierTdsQuarters.Add(new IndiaQuarterlyTdsRow { Quarter = "Jul–Sep".Translate(), Due = "31-10-2026", Payments = "0", Taken = Amount(0m), Status = none });
        SupplierTdsQuarters.Add(new IndiaQuarterlyTdsRow
        {
            Quarter = "Oct–Dec".Translate(), Due = "31-01-2027", Payments = "3", Taken = Amount(1_080m), Status = "Ready".Translate(), Tone = IndiaTone.Info, IsReady = true,
        });
        SupplierTdsQuarters.Add(new IndiaQuarterlyTdsRow { Quarter = "Jan–Mar".Translate(), Due = "31-05-2027", Status = "Open".Translate() });

        TdsCertificates.Add(new IndiaTdsCertificate
        {
            Quarter = "Oct–Dec".Translate(), Supplier = ganesh.Name, Tds = Amount(1_080m), ReadyOn = "from {0}".TranslateFormat("15-02-2027"),
            Status = "Not ready".Translate(),
        });

        TcsSales.Add(new IndiaTcsSale
        {
            Date = "20-12-2026", Customer = TcsInvoiceCustomer, Pan = "AAKFS2210G", Goods = "Scrap".Translate(),
            Sale = Amount(50_400m), Tcs = Amount(504m), PaidToGovernment = "06-01-2027",
        });
    }

    #endregion

    #region I1 Tax Return Summary, I2 Advance tax

    [ObservableProperty]
    private bool _isIncomeTaxOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIncomeTaxSummaryTab), nameof(IsIncomeTaxAdvanceTab))]
    private int _incomeTaxTab;

    public bool IsIncomeTaxSummaryTab => IncomeTaxTab == 0;

    public bool IsIncomeTaxAdvanceTab => IncomeTaxTab == 2;

    /// <summary>On for ITR-4's presumptive figures; off shows ITR-3's figures from the books.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IncomeTaxForm), nameof(IncomeTaxSections), nameof(IncomeTaxFooter), nameof(UsesBooksForIncomeTax))]
    private bool _usesPresumptiveScheme = true;

    public bool UsesBooksForIncomeTax => !UsesPresumptiveScheme;

    public IReadOnlyList<string> IncomeTaxYears { get; } = ["2026-27 · so far".Translate(), "2025-26"];

    [ObservableProperty]
    private string _incomeTaxYear = "2026-27 · so far".Translate();

    public IReadOnlyList<string> TaxRegimes { get; } = ["New regime".Translate(), "Old regime".Translate()];

    [ObservableProperty]
    private string _taxRegime = "New regime".Translate();

    public string IncomeTaxForm => UsesPresumptiveScheme
        ? "ITR-4 (Sugam), presumptive scheme: your turnover is under {0} and {1} of it came in by bank, UPI or card, so you can declare 6% of it as profit (8% of cash sales) and skip full accounts."
            .TranslateFormat("₹3 crore", "96%")
        : "ITR-3, from your books: with the presumptive scheme off, the return needs your trading account and profit and loss.".Translate();

    public IReadOnlyList<string> IncomeTaxProblems { get; } =
        ["Depreciation: enter the figure from your income tax depreciation schedule.".Translate()];

    public string IncomeTaxFooter => UsesPresumptiveScheme
        ? "Enter these in the income tax e-filing portal's ITR-4 with your return. Due {0}.".TranslateFormat("31 August 2027")
        : "Enter these in the income tax e-filing portal's ITR-3 with your return. Due {0}.".TranslateFormat("31 August 2027");

    public IReadOnlyList<IndiaIncomeTaxSection> IncomeTaxSections => UsesPresumptiveScheme ? _presumptiveSections : _booksSections;

    private readonly List<IndiaIncomeTaxSection> _presumptiveSections = [];

    private readonly List<IndiaIncomeTaxSection> _booksSections = [];

    public string AdvanceTaxIntro { get; } =
        "You'll owe about {0} for {1}. That's over {2}, so it's paid during the year. With the presumptive scheme you can pay it all by {3}."
            .TranslateFormat(RupeesWhole(IncomeTaxFullYear), "2026-27", RupeesWhole(10_000m), "15 March 2027");

    public IReadOnlyList<IndiaAdvanceTaxRow> AdvanceTaxRows { get; } =
    [
        new() { Due = DocumentDate(AdvanceTaxDue), PayByThen = "{0} (100%)".TranslateFormat(Amount(IncomeTaxFullYear)), Paid = Amount(0m), StillToPay = Amount(IncomeTaxFullYear) },
    ];

    public string TaxOthersTook { get; } = Amount(0m);

    [RelayCommand]
    private void CloseIncomeTax() => IsIncomeTaxOpen = false;

    private void FillIncomeTax()
    {
        var soFar = "So far".Translate();
        var fullYear = "Full year, estimate".Translate();

        _presumptiveSections.Add(new IndiaIncomeTaxSection
        {
            Title = "Business income (presumptive, was section 44AD)".Translate(),
            SoFarHeading = soFar,
            FullYearHeading = fullYear,
            Lines =
            [
                new() { Number = "E1a(i)", Name = "Turnover by bank, UPI, card or cheque".Translate(), SoFar = Amount(1_78_94_400m), FullYear = Amount(2_40_00_000m) },
                new() { Number = "E1a(ii)", Name = "Turnover in cash".Translate(), SoFar = Amount(7_45_600m), FullYear = Amount(10_00_000m) },
                new() { Number = "E1b(i)", Name = "Profit at 6% of non-cash turnover".Translate(), SoFar = Amount(10_73_664m), FullYear = Amount(14_40_000m) },
                new() { Number = "E1b(ii)", Name = "Profit at 8% of cash turnover".Translate(), SoFar = Amount(59_648m), FullYear = Amount(80_000m) },
                new()
                {
                    Number = "E1c", Name = "Business income".Translate(), Detail = "You can declare more than this, not less.".Translate(),
                    SoFar = Amount(PresumptiveProfitSoFar), FullYear = Amount(PresumptiveProfitFullYear), IsTotal = true,
                },
            ],
        });
        _presumptiveSections.Add(new IndiaIncomeTaxSection
        {
            Title = "Financial details at year end".Translate(),
            Lines =
            [
                new() { Number = "E15", Name = "Sundry creditors".Translate(), SoFar = Amount(3_08_500m) },
                new() { Number = "E19", Name = "Stock".Translate(), SoFar = Amount(38_60_000m) },
                new() { Number = "E20", Name = "Sundry debtors".Translate(), SoFar = Amount(4_12_000m) },
                new() { Number = "E21", Name = "Bank balances".Translate(), SoFar = Amount(6_84_200m) },
                new() { Number = "E22", Name = "Cash in hand".Translate(), SoFar = Amount(42_300m) },
            ],
        });
        _presumptiveSections.Add(TaxSection(PresumptiveProfitFullYear));

        _booksSections.Add(new IndiaIncomeTaxSection
        {
            Title = "Trading account".Translate(),
            SoFarHeading = soFar,
            Lines =
            [
                new() { Name = "Sales".Translate(), SoFar = Amount(TurnoverThisYear) },
                new() { Name = "Opening stock".Translate(), SoFar = Amount(32_00_000m) },
                new() { Name = "Purchases".Translate(), SoFar = Amount(1_28_40_000m) },
                new() { Name = "Closing stock".Translate(), SoFar = Amount(38_60_000m) },
                new() { Name = "Gross profit".Translate(), SoFar = Amount(64_60_000m), IsTotal = true },
            ],
        });
        _booksSections.Add(new IndiaIncomeTaxSection
        {
            Title = "Profit and loss".Translate(),
            Lines =
            [
                new() { Name = "Salaries and wages".Translate(), SoFar = Amount(22_51_840m) },
                new() { Name = "Staff PF, ESI and welfare".Translate(), SoFar = Amount(1_44_410m) },
                new() { Name = "Rent".Translate(), SoFar = Amount(4_05_000m) },
                new() { Name = "Contract work".Translate(), SoFar = Amount(1_08_000m) },
                new() { Name = "Legal and professional fees".Translate(), SoFar = Amount(1_35_000m) },
                new() { Name = "Power and fuel".Translate(), SoFar = Amount(75_600m) },
                new() { Name = "Freight".Translate(), SoFar = Amount(3_24_000m) },
                new() { Name = "Advertising".Translate(), SoFar = Amount(2_10_000m) },
                new() { Name = "Repairs".Translate(), SoFar = Amount(92_000m) },
                new() { Name = "Other expenses".Translate(), SoFar = Amount(5_02_150m) },
                new()
                {
                    Name = "Depreciation".Translate(),
                    Detail = "Enter the figure from your income tax depreciation schedule, which uses different rates from your books. Your books show {0}."
                        .TranslateFormat(Rupees(3_40_000m)),
                    SoFar = "Pending".Translate(), IsPending = true,
                },
                new()
                {
                    Name = "Net profit".Translate(),
                    Detail = "Worked out once depreciation is entered. With your books' figure it would be {0}.".TranslateFormat(Rupees(BooksProfitSoFar)),
                    SoFar = "Pending".Translate(), IsTotal = true, IsPending = true,
                },
            ],
        });
    }

    private static IndiaIncomeTaxSection TaxSection(decimal income) => new()
    {
        Title = "Tax".Translate(),
        ShowsRegime = true,
        Lines =
        [
            new() { Name = "Total income".Translate(), FullYear = Amount(income) },
            new() { Name = "Tax".Translate(), FullYear = Amount(1_08_000m) },
            new() { Name = "Health and education cess (4%)".Translate(), FullYear = Amount(4_320m) },
            new() { Name = "Tax for the year".Translate(), FullYear = Amount(IncomeTaxFullYear), IsTotal = true },
            new() { Name = "Advance tax paid".Translate(), FullYear = Amount(0m) },
            new() { Name = "Still to pay".Translate(), FullYear = Amount(IncomeTaxFullYear), IsTotal = true },
        ],
    };

    #endregion
}

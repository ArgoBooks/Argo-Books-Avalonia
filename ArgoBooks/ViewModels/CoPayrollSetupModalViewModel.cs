using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Colombian payroll setup: the employer's exemption, the ARL, caja and PILA operator, the pay day, and the nómina electrónica numbering.</summary>
public partial class CoPayrollSetupModalViewModel : ViewModelBase
{
    public static readonly string[] Arls = ["ARL SURA", "Positiva", "Colmena Seguros", "AXA Colpatria", "Seguros Bolívar", "La Equidad Seguros", "Seguros de Vida Alfa", "Liberty Seguros"];

    public static readonly string[] Cajas = ["Comfama", "Comfenalco Antioquia", "Compensar", "Colsubsidio", "Cafam", "Comfandi", "Comfenalco Valle", "Combarranquilla", "Comfacundi"];

    public static readonly string[] Operators = ["Aportes en Línea", "SOI", "Mi Planilla", "Asopagos", "Simple", "Enlace Operativo", "Arus"];

    public event EventHandler? SetupSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The NIT with its check digit, from DIAN settings.</summary>
    [ObservableProperty]
    private string _nit = string.Empty;

    /// <summary>When the PILA is due for this NIT, such as "The 7th business day of the next month, for a NIT ending in 36".</summary>
    [ObservableProperty]
    private string _pilaDayLine = string.Empty;

    [ObservableProperty]
    private bool _exempt1141 = true;

    public IReadOnlyList<string> ArlChoices => Arls;

    [ObservableProperty]
    private string? _arl;

    public IReadOnlyList<string> CajaChoices => Cajas;

    [ObservableProperty]
    private string? _caja;

    public IReadOnlyList<string> OperatorChoices => Operators;

    [ObservableProperty]
    private string? _pilaOperator;

    public IReadOnlyList<string> FrequencyChoices { get; } = ["Monthly".Translate(), "Twice a month".Translate()];

    [ObservableProperty]
    private int _frequencyIndex;

    public IReadOnlyList<string> PayDayChoices { get; } = ["Last business day of the month".Translate(), "The 30th, or the business day before".Translate()];

    [ObservableProperty]
    private int _payDayIndex;

    [ObservableProperty]
    private string _nominaPrefix = "NE";

    [ObservableProperty]
    private string _nextNominaNumber = "1";

    [ObservableProperty]
    private string _adjustmentPrefix = "NA";

    [ObservableProperty]
    private string _nextAdjustmentNumber = "1";

    public IReadOnlyList<string> SendDayChoices { get; } = [.. Enumerable.Range(1, 10).Select(d => "Day {0} of the next month".TranslateFormat(d))];

    [ObservableProperty]
    private int _sendDayIndex = 2;

    /// <summary>How the nómina electrónica reaches DIAN, such as "Through Dataico, with the account in Settings, E-invoicing."</summary>
    [ObservableProperty]
    private string _sendingLine = string.Empty;

    [ObservableProperty]
    private bool _canSend;

    public void Open()
    {
        Load();
        IsOpen = true;
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    private void Load()
    {
        if (Data is not { } data)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        string? nit = CoPayrollService.EmployerNit(data);
        Nit = string.IsNullOrWhiteSpace(nit) ? string.Empty : DianIds.Format(nit);
        string digits = DianIds.Digits(nit);
        PilaDayLine = digits.Length < 2
            ? "Add the NIT under Settings, E-invoicing to see the PILA day.".Translate()
            : "The PILA is due on the {0} business day of the next month, for a NIT ending in {1}.".TranslateFormat(
                PayRunsPageViewModel.CoOrdinal(CoPayrollService.PilaBusinessDay(nit)), digits[^2..]);
        Exempt1141 = setup.Exempt1141;
        Arl = Arls.Contains(setup.Arl) ? setup.Arl : null;
        Caja = Cajas.Contains(setup.Caja) ? setup.Caja : null;
        PilaOperator = Operators.Contains(setup.PilaOperator) ? setup.PilaOperator : null;
        FrequencyIndex = setup.Frequency == PayFrequency.SemiMonthly ? 1 : 0;
        PayDayIndex = setup.PayDay == 30 ? 1 : 0;
        NominaPrefix = setup.NominaPrefix;
        NextNominaNumber = setup.NextNominaNumber.ToString();
        AdjustmentPrefix = setup.AdjustmentPrefix;
        NextAdjustmentNumber = setup.NextAdjustmentNumber.ToString();
        SendDayIndex = Math.Clamp(setup.SendDay - 1, 0, 9);

        var dian = data.Settings.EInvoicing?.Colombia;
        CanSend = dian is { SendsPayroll: true } && !string.IsNullOrWhiteSpace(dian.Provider);
        SendingLine = CanSend
            ? "Through {0}, with the account in Settings, E-invoicing. DIAN gives each document its CUNE.".TranslateFormat(dian!.Provider)
            : "Connect a proveedor tecnológico under Settings, E-invoicing to send the nómina electrónica from here.".Translate();
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ??= new CoPayrollSetup();
        setup.Exempt1141 = Exempt1141;
        setup.Arl = Arl ?? string.Empty;
        setup.Caja = Caja ?? string.Empty;
        setup.PilaOperator = PilaOperator ?? string.Empty;
        setup.Frequency = FrequencyIndex == 1 ? PayFrequency.SemiMonthly : PayFrequency.Monthly;
        setup.PayDay = PayDayIndex == 1 ? 30 : 0;
        setup.NominaPrefix = NominaPrefix.Trim().ToUpperInvariant();
        setup.NextNominaNumber = int.TryParse(NextNominaNumber, out int next) && next > 0 ? next : setup.NextNominaNumber;
        setup.AdjustmentPrefix = AdjustmentPrefix.Trim().ToUpperInvariant();
        setup.NextAdjustmentNumber = int.TryParse(NextAdjustmentNumber, out int nextAdjustment) && nextAdjustment > 0 ? nextAdjustment : setup.NextAdjustmentNumber;
        setup.SendDay = SendDayIndex + 1;
        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        SetupSaved?.Invoke(this, EventArgs.Empty);
    }
}

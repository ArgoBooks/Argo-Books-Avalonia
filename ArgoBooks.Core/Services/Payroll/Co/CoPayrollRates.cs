namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>The figures Colombian payroll is worked out with for a year: the minimum wage, the transport allowance, the UVT and the contribution rates.</summary>
public sealed record CoPayrollRates
{
    public string EditionId { get; init; } = string.Empty;

    public int Year { get; init; }

    /// <summary>The salario mínimo mensual legal vigente.</summary>
    public decimal MinimumWage { get; init; }

    /// <summary>The auxilio de transporte, paid to staff earning up to two minimum wages.</summary>
    public decimal TransportAllowance { get; init; }

    /// <summary>The unidad de valor tributario the withholding table is written in.</summary>
    public decimal Uvt { get; init; }

    /// <summary>Monthly hours the hourly value is worked out over: a 42-hour week makes 210.</summary>
    public decimal MonthlyHours { get; init; }

    public decimal NightSurcharge { get; init; }

    public decimal OvertimeDay { get; init; }

    public decimal HolidaySurchargeBefore { get; init; }

    public decimal HolidaySurchargeAfter { get; init; }

    /// <summary>The day in the year the Sunday and holiday surcharge steps up, as Ley 2466 de 2025 art. 14 phases it in.</summary>
    public DateTime HolidaySurchargeRisesOn { get; init; }

    public decimal HolidaySurcharge(DateTime day) => day < HolidaySurchargeRisesOn ? HolidaySurchargeBefore : HolidaySurchargeAfter;

    /// <summary>The initial ARL rate for each risk class, I to V.</summary>
    public IReadOnlyList<decimal> ArlRates { get; init; } = [];

    public decimal ArlRate(int riskClass) => ArlRates[Math.Clamp(riskClass, 1, 5) - 1];

    public static readonly CoPayrollRates Y2027 = new()
    {
        EditionId = "CO-2027",
        Year = 2027,
        MinimumWage = 1_927_746m,
        TransportAllowance = 294_254m,
        Uvt = 55_673m,
        MonthlyHours = 210m,
        NightSurcharge = 0.35m,
        OvertimeDay = 1.25m,
        HolidaySurchargeBefore = 0.90m,
        HolidaySurchargeAfter = 1.00m,
        HolidaySurchargeRisesOn = new DateTime(2027, 7, 1),
        ArlRates = [0.00522m, 0.01044m, 0.02436m, 0.04350m, 0.06960m],
    };

    /// <summary>The figures for the year a day falls in; the 2027 edition stands in until the next year's decree is out.</summary>
    public static CoPayrollRates For(DateTime day) => Y2027;

    /// <summary>The employee's health rate, one rate on the whole IBC by how many minimum wages it is (Ley 100 art. 204 as Ley 2646 de 2026 writes it).</summary>
    public decimal EmployeeHealthRate(decimal ibc)
    {
        decimal wages = ibc / MinimumWage;
        return wages <= 3m ? 0.04m : wages <= 4m ? 0.045m : wages <= 10m ? 0.055m : wages <= 20m ? 0.06m : 0.065m;
    }

    /// <summary>The fondo de solidaridad pensional rate until the pension reform's table starts on 1 April 2027.</summary>
    public decimal SolidarityRate(decimal ibc)
    {
        decimal wages = ibc / MinimumWage;
        return wages < 4m ? 0m : wages < 16m ? 0.01m : wages < 17m ? 0.012m : wages < 18m ? 0.014m : wages < 19m ? 0.016m : wages < 20m ? 0.018m : 0.02m;
    }

    /// <summary>The monthly withholding of ET art. 383 on a base in UVT, in UVT.</summary>
    public static decimal WithholdingUvt(decimal baseUvt) => baseUvt switch
    {
        <= 65m => 0m,
        <= 95m => (baseUvt - 65m) * 0.09m,
        <= 150m => (baseUvt - 95m) * 0.19m + 3m,
        <= 360m => (baseUvt - 150m) * 0.28m + 13m,
        <= 640m => (baseUvt - 360m) * 0.33m + 72m,
        <= 945m => (baseUvt - 640m) * 0.35m + 164m,
        <= 2300m => (baseUvt - 945m) * 0.37m + 271m,
        _ => (baseUvt - 2300m) * 0.39m + 772m,
    };
}

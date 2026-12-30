namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The kinds of Singapore return marked as filed, as <see cref="Models.Payroll.PayrollFiledReturn.Kind"/> holds them.</summary>
public static class SgFilingKinds
{
    /// <summary>A CPF EZPay submission, keyed by the wage month and advice code, such as "2026-12|01".</summary>
    public const string EzPay = "ezpay";

    /// <summary>The year's IR8A submission, keyed by the year, such as "2026".</summary>
    public const string Ir8a = "ir8a";
}

using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Services;

/// <summary>The Colombian payroll windows the Employees and Pay Runs pages open for a company in Colombia, in place of the Canadian ones.</summary>
public static class CoPayrollWindows
{
    public static void OpenAddEmployee() => App.CoPayrollHub?.Employee.OpenAdd();

    public static void OpenEditEmployee(Employee employee) => App.CoPayrollHub?.Employee.OpenEdit(employee);

    public static void OpenSetup() => App.CoPayrollHub?.Setup.Open();

    public static void OpenRunPayroll() => App.CoPayrollHub?.PayRun.Open();

    /// <summary>The month's nómina electrónica: the documents sent to DIAN and their notas de ajuste.</summary>
    public static void OpenNomina() => App.CoPayrollHub?.Nomina.Open();

    /// <summary>The month's PILA: what each subsystem is owed, and the payment once made.</summary>
    public static void OpenPila() => App.CoPayrollHub?.Pila.Open();

    /// <summary>The social benefits: last year's cesantías and their interest, and what this year has built up.</summary>
    public static void OpenPrestaciones() => App.CoPayrollHub?.Prestaciones.Open();
}

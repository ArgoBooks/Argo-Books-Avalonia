namespace ArgoBooks.Core.Models.Payroll;

/// <summary>What the shared edition loader needs from a South African, Singapore or Irish rate edition.</summary>
public interface IPayrollEdition
{
    string EditionId { get; }
    int Revision { get; }
    int FormatVersion { get; }
    DateTime EffectiveFrom { get; }
    DateTime EffectiveTo { get; }
    bool Covers(DateTime date);
}

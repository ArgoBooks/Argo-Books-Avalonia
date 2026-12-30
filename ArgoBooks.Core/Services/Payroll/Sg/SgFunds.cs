using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Works out the self-help group funds and the Community Chest donation taken from an employee's pay, and the body each one is paid to.</summary>
public static class SgFunds
{
    /// <summary>The funds the employee falls under by citizenship, pass, race and religion, opted out or not, plus Community Chest when the employee signed up for it.</summary>
    public static IReadOnlyList<SgFund> Applies(SgEmployee sg)
    {
        bool local = sg.Citizenship is SgCitizenship.Citizen or SgCitizenship.PermanentResident;
        var funds = new List<SgFund>();
        if (local && sg.Race == SgRace.Chinese)
            funds.Add(SgFund.Cdac);
        if (local && sg.Race == SgRace.Eurasian)
            funds.Add(SgFund.Ecf);
        if (sg.Muslim)
            funds.Add(SgFund.Mbmf);
        if (sg.Race == SgRace.Indian && (local || sg.Pass == SgPass.EmploymentPass))
            funds.Add(SgFund.Sinda);
        if (Choice(sg, SgFund.CommunityChest) is { Mode: SgFundMode.Fixed })
            funds.Add(SgFund.CommunityChest);
        return funds;
    }

    /// <summary>Each fund's amount on the month's total wages before any CPF ceiling, none at all at or below the edition's minimum wages, and none for a fund opted out of.</summary>
    public static IReadOnlyList<SgFundAmount> For(SgFundRates funds, SgEmployee sg, decimal totalWages)
    {
        if (totalWages <= funds.MinimumWages)
            return [];

        bool cpfAccount = HasCpfAccount(sg.IdNumber);
        var amounts = new List<SgFundAmount>();
        foreach (SgFund fund in Applies(sg))
        {
            SgFundChoice? choice = Choice(sg, fund);
            (decimal amount, decimal mendaki) = choice switch
            {
                { Mode: SgFundMode.OptedOut } => (0m, 0m),
                { Mode: SgFundMode.Fixed } => Fixed(funds, fund, choice, totalWages),
                _ => FromTable(funds, fund, totalWages),
            };
            if (amount > 0m)
                amounts.Add(new SgFundAmount(fund, amount, mendaki, Agency(fund, cpfAccount)));
        }

        return amounts;
    }

    private static SgFundChoice? Choice(SgEmployee sg, SgFund fund) => sg.Funds.FirstOrDefault(c => c.Fund == fund);

    private static (decimal Amount, decimal Mendaki) Fixed(SgFundRates funds, SgFund fund, SgFundChoice choice, decimal totalWages) => fund switch
    {
        SgFund.Mbmf when choice.MbmfParts is { } parts => (parts.Total, parts.Mendaki),
        // The Eurasian Community Fund lets an employee give more than its table but never less.
        SgFund.Ecf => (Math.Max(choice.FixedAmount, FromTable(funds, fund, totalWages).Amount), 0m),
        _ => (choice.FixedAmount, 0m),
    };

    private static (decimal Amount, decimal Mendaki) FromTable(SgFundRates funds, SgFund fund, decimal totalWages)
    {
        SgFundBand band = funds.Tables.FirstOrDefault(t => t.Fund == fund)?.Bands.FirstOrDefault(b => b.UpTo is not { } upTo || totalWages <= upTo)
                          ?? throw new SgPayrollNotSupportedException($"The payroll tables have no {fund.ToString().ToUpperInvariant()} amounts.");
        return (band.Amount, band.Mendaki ?? 0m);
    }

    private static string Agency(SgFund fund, bool cpfAccount) => (fund, cpfAccount) switch
    {
        (SgFund.Mbmf, false) => SgAgencies.Muis,
        (SgFund.Sinda, false) => SgAgencies.Sinda,
        _ => SgAgencies.Cpf,
    };

    // CPF Board's submission names an employee only by an NRIC starting S or T, so anyone else's MBMF and SINDA are paid to the fund itself.
    private static bool HasCpfAccount(string? id)
    {
        string value = (id ?? string.Empty).Trim().ToUpperInvariant();
        return value.Length == 9 && value[0] is 'S' or 'T' && value[1..8].All(char.IsAsciiDigit) && char.IsAsciiLetter(value[8]);
    }
}

namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>One kind of pay, such as Basic salary or Bonus, with how CPF counts it and the IR8A box it goes in.</summary>
public sealed class SgPayItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public SgItemRole Role { get; set; }

    [JsonPropertyName("paidAs")]
    public SgPaidAs PaidAs { get; set; }

    [JsonPropertyName("cpf")]
    public SgCpfWage Cpf { get; set; }

    [JsonPropertyName("ir8aBox")]
    public SgIr8aBox Ir8aBox { get; set; }

    /// <summary>Why an item marked not taxable is, as the user picked it; null for a taxable item.</summary>
    [JsonPropertyName("notTaxableReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotTaxableReason { get; set; }

    /// <summary>Counts toward the gross rate of pay that leave, notice and holidays are paid at.</summary>
    [JsonPropertyName("inGrossRate")]
    public bool InGrossRate { get; set; }

    /// <summary>One of the items every Singapore payroll starts with, which can be renamed but not deleted.</summary>
    [JsonPropertyName("builtIn")]
    public bool BuiltIn { get; set; }

    /// <summary>The items a new Singapore payroll starts with, as the pay items window lists them.</summary>
    public static List<SgPayItem> Defaults() =>
    [
        BuiltInItem("basic", "Basic salary", SgItemRole.Basic, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Salary, inGrossRate: true),
        BuiltInItem("fixed-allowance", "Fixed allowance", SgItemRole.FixedAllowance, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Allowances, inGrossRate: true),
        BuiltInItem("transport", "Transport allowance", SgItemRole.TransportAllowance, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Allowances),
        BuiltInItem("overtime", "Overtime", SgItemRole.Overtime, SgPaidAs.OvertimeHours, SgCpfWage.Ordinary, SgIr8aBox.Salary),
        BuiltInItem("rest-day", "Rest day pay", SgItemRole.RestDay, SgPaidAs.DaysDailyBasic, SgCpfWage.Ordinary, SgIr8aBox.Salary),
        BuiltInItem("public-holiday", "Public holiday pay", SgItemRole.PublicHoliday, SgPaidAs.DaysDailyBasic, SgCpfWage.Ordinary, SgIr8aBox.Salary),
        BuiltInItem("commission", "Commission", SgItemRole.Commission, SgPaidAs.OneOff, SgCpfWage.Ordinary, SgIr8aBox.Commission),
        BuiltInItem("aws", "Annual wage supplement", SgItemRole.Aws, SgPaidAs.OneOff, SgCpfWage.Additional, SgIr8aBox.Bonus),
        BuiltInItem("bonus", "Bonus", SgItemRole.Bonus, SgPaidAs.OneOff, SgCpfWage.Additional, SgIr8aBox.Bonus),
        BuiltInItem("leave-not-taken", "Leave not taken", SgItemRole.LeaveNotTaken, SgPaidAs.DaysDailyGross, SgCpfWage.Additional, SgIr8aBox.Salary),
        BuiltInItem("director-fees", "Director's fees", SgItemRole.DirectorFees, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.DirectorFees),
        BuiltInItem("notice-pay", "Salary in lieu of notice", SgItemRole.NoticePay, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.LumpSum),
        BuiltInItem("retrenchment", "Retrenchment benefit", SgItemRole.Retrenchment, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.LossOfOffice),
    ];

    private static SgPayItem BuiltInItem(string id, string name, SgItemRole role, SgPaidAs paidAs, SgCpfWage cpf, SgIr8aBox box, bool inGrossRate = false) => new()
    {
        Id = id,
        Name = name,
        Role = role,
        PaidAs = paidAs,
        Cpf = cpf,
        Ir8aBox = box,
        InGrossRate = inGrossRate,
        BuiltIn = true,
    };
}

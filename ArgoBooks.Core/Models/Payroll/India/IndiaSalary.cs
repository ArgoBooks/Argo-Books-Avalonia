namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>An employee's monthly salary from a date, by component. A raise is a new salary with a later date, and a pay run uses the salary in force on each day.</summary>
public class IndiaSalary
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("components")]
    public List<IndiaComponentAmount> Components { get; set; } = [];

    [JsonIgnore]
    public decimal MonthlyGross => Components.Sum(c => c.Amount);
}

/// <summary>An amount paid under one salary component: a monthly amount on a salary, or a one-off amount on a pay run.</summary>
public class IndiaComponentAmount
{
    /// <summary>The id of the component in the payroll setup.</summary>
    [JsonPropertyName("componentId")]
    public string ComponentId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The part of a one-off amount that is free of income tax, such as gratuity within the tax-free limit.</summary>
    [JsonPropertyName("taxExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TaxExempt { get; set; }
}

/// <summary>What an employee's Provident Fund is worked out on.</summary>
public enum IndiaPfWageBasis
{
    /// <summary>Code wages up to the wage ceiling, the legal minimum.</summary>
    CodeWagesUpToCeiling,

    /// <summary>All of Code wages, above the ceiling too, for the employee and the employer's PF part; pension and EDLI stay at the ceiling.</summary>
    AllCodeWages,

    /// <summary>Basic pay, dearness allowance and retaining allowance, up to the wage ceiling.</summary>
    BasicUpToCeiling,
}

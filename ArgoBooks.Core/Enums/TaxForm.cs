namespace ArgoBooks.Core.Enums;

/// <summary>The tax form a year's income and expenses are laid out on.</summary>
public enum TaxForm
{
    /// <summary>Canada's Statement of Business or Professional Activities.</summary>
    T2125,

    /// <summary>The US Profit or Loss From Business.</summary>
    ScheduleC,

    /// <summary>The UK's short self-employment pages of the Self Assessment return, for a turnover under £90,000.</summary>
    SA103S,

    /// <summary>The UK's full self-employment pages of the Self Assessment return.</summary>
    SA103F,

    /// <summary>Item P8 of Australia's business and professional items schedule for individuals.</summary>
    BpiSchedule,

    /// <summary>New Zealand's schedule of business income, which goes with the IR3 return.</summary>
    IR3B,

    /// <summary>The extracts from accounts, adjustments and capital allowances of Ireland's Form 11.</summary>
    Form11,

    /// <summary>India's ITR-3: the trading account and profit and loss from the books, for an owner not using the presumptive scheme.</summary>
    Itr3,

    /// <summary>India's ITR-4 (Sugam): the presumptive scheme's share of turnover as profit, without full accounts.</summary>
    Itr4
}

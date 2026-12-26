namespace ArgoBooks.Core.Enums;

/// <summary>The income tax return a Canadian or US business files when it isn't reported on the T2125 or Schedule C.</summary>
public enum OtherTaxReturn
{
    /// <summary>A Canadian corporation's T2.</summary>
    CanadianCorporation,

    /// <summary>A Canadian co-operative, which also files a T2.</summary>
    CanadianCoOperative,

    /// <summary>A Canadian non-profit's T1044, or a registered charity's T3010.</summary>
    CanadianNonProfit,

    /// <summary>A US partnership's Form 1065.</summary>
    UsPartnership,

    /// <summary>A US S corporation's Form 1120-S.</summary>
    UsSCorporation,

    /// <summary>A US C corporation's Form 1120.</summary>
    UsCCorporation,

    /// <summary>A US non-profit's Form 990.</summary>
    UsNonProfit
}

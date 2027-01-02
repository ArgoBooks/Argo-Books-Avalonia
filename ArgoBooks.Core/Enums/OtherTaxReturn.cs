namespace ArgoBooks.Core.Enums;

/// <summary>The income tax return a business files when it isn't reported on the form the tax return summary covers.</summary>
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
    UsNonProfit,

    /// <summary>A UK partnership's or LLP's Partnership Tax Return (SA800), with each partner's share on their own SA104.</summary>
    UkPartnership,

    /// <summary>A UK limited company's Company Tax Return (CT600).</summary>
    UkLimitedCompany,

    /// <summary>A UK charity's Company Tax Return (CT600), or a Trust and Estate Tax Return (SA900) for a charitable trust.</summary>
    UkCharity,

    /// <summary>An Australian partnership's partnership tax return.</summary>
    AuPartnership,

    /// <summary>An Australian company's company tax return.</summary>
    AuCompany,

    /// <summary>An Australian trust's trust tax return.</summary>
    AuTrust,

    /// <summary>An Australian non-profit's company tax return, when its income is taxable.</summary>
    AuNonProfit,

    /// <summary>A New Zealand partnership's or look-through company's IR7, with each owner's share on their own return.</summary>
    NzPartnership,

    /// <summary>A New Zealand company's IR4.</summary>
    NzCompany,

    /// <summary>A New Zealand trust's IR6.</summary>
    NzTrust,

    /// <summary>A New Zealand non-profit's own return, such as a club or society's IR9, unless it is exempt.</summary>
    NzNonProfit,

    /// <summary>An Irish partnership's Form 1 (Firms), with each partner also filing a Form 11.</summary>
    IePartnership,

    /// <summary>An Irish company's CT1.</summary>
    IeCompany,

    /// <summary>An Irish charity's own return, such as a CT1 for a charity that is a company, unless it is exempt.</summary>
    IeCharity,

    /// <summary>An Indian partnership firm's or LLP's ITR-5, or a firm's ITR-4 under the presumptive scheme.</summary>
    IndiaFirm,

    /// <summary>An Indian company's ITR-6.</summary>
    IndiaCompany,

    /// <summary>An Indian trust's, society's or other non-profit's ITR-7.</summary>
    IndiaNonProfit
}

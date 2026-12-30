namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>Why someone's employment ends, which decides when final pay is due, whether gratuity needs five years and what the EPFO and ESIC are told.</summary>
public enum IndiaLeavingReason
{
    Resigned,
    Dismissed,
    Retrenched,
    Retired,
    ContractEnded,
    Death,

    /// <summary>Permanently disabled and no longer able to work.</summary>
    Disablement,
}

public enum IndiaGratuityStatus
{
    Due,

    /// <summary>Not enough years of service yet.</summary>
    TooSoon,

    /// <summary>Dismissed for misconduct, which takes the gratuity away.</summary>
    Forfeited,

    /// <summary>The business doesn't pay gratuity and isn't big enough to have to.</summary>
    Off,
}

public enum IndiaBonusStatus
{
    Eligible,

    /// <summary>Code wages are above the bonus wage ceiling in every month counted.</summary>
    WagesOver,

    /// <summary>Fewer days worked in the accounting year than bonus needs.</summary>
    TooFewDays,

    /// <summary>Dismissed for misconduct, which takes the bonus away.</summary>
    Disqualified,

    /// <summary>The business doesn't pay bonus and isn't big enough to have to.</summary>
    Off,
}

/// <summary>The full and final settlement of someone who leaves, kept on their last pay run line so the statement can be printed again as it was paid.</summary>
public class IndiaSettlement
{
    [JsonPropertyName("lastWorkingDay")]
    public DateTime LastWorkingDay { get; set; }

    [JsonPropertyName("reason")]
    public IndiaLeavingReason Reason { get; set; }

    /// <summary>Dismissed for fraud, violence, theft, sabotage or sexual harassment, which takes away the bonus and gratuity.</summary>
    [JsonPropertyName("misconduct")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Misconduct { get; set; }

    /// <summary>The day the law says final pay is due.</summary>
    [JsonPropertyName("payBy")]
    public DateTime PayBy { get; set; }

    [JsonPropertyName("serviceYears")]
    public int ServiceYears { get; set; }

    [JsonPropertyName("serviceMonths")]
    public int ServiceMonths { get; set; }

    /// <summary>Days of leave not taken that the settlement pays.</summary>
    [JsonPropertyName("leaveDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeaveDays { get; set; }

    /// <summary>Days of notice the business pays instead of letting the employee work them.</summary>
    [JsonPropertyName("noticePaidDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal NoticePaidDays { get; set; }

    /// <summary>Days of notice the employee didn't serve, recovered from the settlement.</summary>
    [JsonPropertyName("noticeShortDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal NoticeShortDays { get; set; }

    /// <summary>The accounting year's bonus wages counted up to the last working day.</summary>
    [JsonPropertyName("bonusWages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal BonusWages { get; set; }

    [JsonPropertyName("bonusPercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal BonusPercent { get; set; }

    /// <summary>The gratuity due on leaving, whether paid in this settlement or later; zero when none is due.</summary>
    [JsonPropertyName("gratuity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Gratuity { get; set; }

    /// <summary>The years of service the gratuity is worked out on, a part year over six months counting as a whole one.</summary>
    [JsonPropertyName("gratuityYears")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int GratuityYears { get; set; }

    /// <summary>Whether gratuity was due, so a reprint says why none was paid.</summary>
    [JsonPropertyName("gratuityStatus")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IndiaGratuityStatus GratuityStatus { get; set; }

    /// <summary>The years of service the reason for leaving needs before gratuity is due.</summary>
    [JsonPropertyName("gratuityNeedsYears")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int GratuityNeedsYears { get; set; }

    /// <summary>Whether bonus was due, so a reprint says why none was paid.</summary>
    [JsonPropertyName("bonusStatus")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public IndiaBonusStatus BonusStatus { get; set; }

    /// <summary>The accounting year the bonus is for, such as 2026-27.</summary>
    [JsonPropertyName("bonusYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BonusYear { get; set; }

    /// <summary>The accounting year before, whose bonus this settlement also pays because it was still owed.</summary>
    [JsonPropertyName("previousBonusYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousBonusYear { get; set; }

    /// <summary>The years of service retrenchment compensation is paid for, a part year over six months counting as a whole one.</summary>
    [JsonPropertyName("retrenchmentYears")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RetrenchmentYears { get; set; }

    /// <summary>The day gratuity has to be paid by.</summary>
    [JsonPropertyName("gratuityPayBy")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? GratuityPayBy { get; set; }

    /// <summary>The gratuity is left out of this settlement and paid later from the Bonus and gratuity window.</summary>
    [JsonPropertyName("gratuityLater")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GratuityLater { get; set; }

    /// <summary>This line pays only the gratuity a settlement left for later.</summary>
    [JsonPropertyName("gratuityOnly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GratuityOnly { get; set; }
}

/// <summary>An amount taken from pay that stays with the business rather than going to government, such as an advance repaid.</summary>
public class IndiaRecovery
{
    public const string AdvanceCode = "advance";

    public const string NoticeCode = "notice";

    // The names are saved in English and translated where they are shown, so they are constants for the translation tool to find.
    public const string AdvanceName = "Advances recovered";
    public const string NoticeName = "Notice not served";

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

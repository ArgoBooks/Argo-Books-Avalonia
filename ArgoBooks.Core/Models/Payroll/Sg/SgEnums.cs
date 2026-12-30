namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>Which identity number the employee has, which decides the IR8A's ID type.</summary>
public enum SgIdType { Nric, Fin, MalaysianIc, Passport }

public enum SgCitizenship { Citizen, PermanentResident, Foreigner }

/// <summary>Which CPF rates a permanent resident pays in the first two years; the higher ones need a joint application to CPF Board.</summary>
public enum SgPrRates { Graduated, FullEmployerGraduatedEmployee, Full }

/// <summary>A foreigner's work pass. SINDA applies to Employment Pass holders of Indian race.</summary>
public enum SgPass { None, EmploymentPass, SPass, WorkPermit, Other }

public enum SgSex { Female, Male }

/// <summary>The race on the NRIC, the first one for a double race, which decides the self-help group fund.</summary>
public enum SgRace { Chinese, Malay, Indian, Eurasian, Other }

/// <summary>The self-help group funds and the Community Chest, which CPF Board collects with CPF.</summary>
public enum SgFund { Cdac, Ecf, Mbmf, Sinda, CommunityChest }

public enum SgFundMode { Table, OptedOut, Fixed }

public enum SgWorkWeek { FiveDays, FiveAndHalfDays, SixDays }

public enum SgPayDay { LastWorkingDay, LastDay }

/// <summary>How CPF counts a pay item: ordinary wages for the month's work, additional wages such as bonuses, or not at all.</summary>
public enum SgCpfWage { Ordinary, Additional, None }

/// <summary>The IR8A box a pay item's amounts go in; a new item starts unset until one is picked.</summary>
public enum SgIr8aBox { Unset, Salary, Bonus, DirectorFees, Allowances, Commission, LumpSum, LossOfOffice, Pension, NotTaxable }

/// <summary>How a pay item's amount is worked out each month.</summary>
public enum SgPaidAs { MonthlyAmount, OneOff, HoursTimesRate, OvertimeHours, DaysDailyBasic, DaysDailyGross }

/// <summary>What a pay item is for, which the engine and the files go by whatever the item is named.</summary>
public enum SgItemRole { Basic, FixedAllowance, TransportAllowance, Overtime, RestDay, PublicHoliday, Commission, Aws, Bonus, LeaveNotTaken, DirectorFees, NoticePay, Retrenchment, Custom }

/// <summary>The kinds of deduction the Employment Act allows, each with its own limit.</summary>
public enum SgDeductionKind { Advance, Loan, Damage, Accommodation, Absence, Other }

public enum SgLeavingReason { Resigned, ResignedWithoutNotice, Dismissed, Retrenched, ContractEnded, Retired, Died }

using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Works out one South African employee's pay for one period: pay items and taxable benefits, PAYE, UIF, SDL, funds and medical aid, what is kept from pay, and leave.</summary>
public sealed class ZaPayrollEngine : IZaPayrollCalculator
{
    public ZaPayResult Calculate(ZaPayInput input)
    {
        if (input.Frequency is not (PayFrequency.Weekly or PayFrequency.Biweekly or PayFrequency.Monthly))
            throw new ZaPayrollNotSupportedException(ZaPayRefusals.TwiceMonthly);
        if (!input.Edition.Covers(input.PayDate))
            throw new ZaPayrollNotSupportedException(ZaPayRefusals.NoRates);

        try
        {
            return new Pay(input).Work();
        }
        catch (ZaPayrollNotSupportedException ex) when (!ZaPayRefusals.IsRefusal(ex.Message))
        {
            // The rules word a missing figure for the developer, so the user sees one sentence the window can translate.
            throw new ZaPayrollNotSupportedException(ZaPayRefusals.MissingFigure);
        }
    }

    /// <summary>One pay being worked out, holding the items and amounts as they build up.</summary>
    private sealed class Pay
    {
        private readonly ZaPayInput _input;
        private readonly Employee _employee;
        private readonly ZaEmployee _za;
        private readonly ZaPayrollRateTable _rates;
        private readonly int _periods;
        private readonly int _taxYear;
        private readonly bool _hourly;
        private readonly decimal _rate;
        private readonly decimal _fullSalary;
        private readonly decimal _hourlyRate;
        private readonly decimal _portion;
        private readonly IReadOnlyList<PayRunLine> _earlier;
        private readonly List<ZaPayItem> _items = [];
        private readonly List<ZaPayNote> _notes = [];
        private readonly List<PayrollStatutoryLine> _funds = [];
        private readonly List<PayrollStatutoryLine> _union = [];
        private PayrollStatutoryLine? _medical;
        private decimal _retirementContributions;
        private bool _belowMinimumWage;

        public Pay(ZaPayInput input)
        {
            _input = input;
            _employee = input.Employee;
            _za = input.Employee.Za ?? new ZaEmployee();
            _rates = input.Edition;
            _periods = ZaTaxYear.PeriodsInYear(input.Frequency);
            _taxYear = ZaTaxYear.For(input.PayDate);
            _hourly = _employee.PayType == PayType.Hourly;
            _rate = RateFor(input.PeriodStart);
            _fullSalary = _hourly ? 0m : Cents(_rate / _periods);
            _hourlyRate = _hourly ? _rate : HourlyRateOfSalary();
            _earlier = input.EarlierThisTaxYear.Where(l => l.EmployeeId == _employee.Id && l.Za != null).ToList();
            _portion = PeriodPortion();
        }

        private string Name => _employee.Name;

        // A final pay for a period an earlier run already paid in full adds no pay period of its own.
        private bool AfterLastDay => ZaPayrollService.LastDayOf(_employee) is { } left && left.Date < _input.PeriodStart.Date;

        private decimal HoursPerWeek => _employee.StandardHoursPerWeek ?? 0m;

        public ZaPayResult Work()
        {
            Earnings();
            Kilometres();
            Benefits();
            Funds();

            decimal remuneration = _items.Sum(i => i.Taxable);
            ZaTaxWorking tax = Tax(remuneration);
            ZaUifLine uif = Uif(remuneration);
            decimal learnershipPay = _za.Minimum.Learnership ? remuneration : 0m;
            bool sdlRegistered = _input.Setup.SdlRegistered;
            decimal sdl = ZaSdl.ForLine(remuneration, tax.RetirementDeduction, learnershipPay, sdlRegistered, _rates.Sdl);
            decimal sdlBase = sdlRegistered ? ZaSdl.Base(remuneration, tax.RetirementDeduction, learnershipPay) : 0m;

            List<PayrollStatutoryLine> statutory =
            [
                Sars(ZaStatutoryCodes.Paye, ZaStatutoryCodes.PayeName, tax.Paye + (_input.Entries.Severance?.Tax ?? 0m), 0m,
                    Math.Max(0m, remuneration - tax.RetirementDeduction)),
                Sars(ZaStatutoryCodes.Uif, ZaStatutoryCodes.UifName, uif.Employee, uif.Employer, uif.Capped),
                Sars(ZaStatutoryCodes.Sdl, ZaStatutoryCodes.SdlName, 0m, sdl, sdlBase),
                .. _funds,
            ];
            if (_medical != null)
                statutory.Add(_medical);
            statutory.AddRange(_union);
            statutory.RemoveAll(s => s.Employee == 0m && s.Employer == 0m);

            decimal gross = _items.Where(i => i.InGross).Sum(i => i.Amount);
            List<ZaRecovery> recoveries = Recoveries(gross - statutory.Sum(s => s.Employee));
            MinimumWage();

            var line = new ZaPayLine
            {
                Statutory = statutory,
                Frequency = _input.Frequency,
                PeriodsInYear = _periods,
                TaxYear = _taxYear,
                Period = PeriodNumber(),
                Items = _items,
                Recoveries = recoveries,
                Tax = tax,
                UifBase = ZaUif.Base(_items, remuneration),
                UifCapped = uif.Capped,
                SdlBase = sdlBase,
                OrdinaryHours = _hourly ? _input.Entries.OrdinaryHours : SalariedHours(),
                OvertimeHours = _input.Entries.OvertimeHours,
                SundayHours = _input.Entries.SundayHours,
                HolidayHours = _input.Entries.HolidayHours,
                LeaveTaken = _input.Entries.LeaveDays,
                LeaveBuilt = AfterLastDay ? 0m : ZaLeave.BuiltPerPay(_za.DaysPerWeek, _periods, _rates.Bcea),
                LeavePaidOut = _input.Entries.LeavePayoutDays,
                CoidaEarnings = ZaCoida.Earnings(_items),
                Severance = _input.Entries.Severance,
                BelowMinimumWage = _belowMinimumWage,
                Entries = _input.Entries,
            };
            decimal net = gross - statutory.Sum(s => s.Employee) - line.TotalRecovered;
            return new ZaPayResult(line, gross, net, _notes);
        }

        #region Pay

        /// <summary>The rate in force for the period: the newest pay change dated on or before the period's first day.</summary>
        private decimal RateFor(DateTime periodStart) =>
            _za.PayChanges.Where(c => c.From.Date <= periodStart.Date).MaxBy(c => c.From)?.Rate ?? _employee.PayRate;

        private decimal HourlyRateOfSalary() => _input.Frequency switch
        {
            PayFrequency.Monthly => ZaBcea.HourlyRate(_fullSalary, HoursPerWeek),
            PayFrequency.Biweekly => ZaBcea.HourlyRateWeekly(_fullSalary / 2m, HoursPerWeek),
            _ => ZaBcea.HourlyRateWeekly(_fullSalary, HoursPerWeek),
        };

        private decimal HoursPerDay =>
            (HoursPerWeek > 0m ? HoursPerWeek : ZaBcea.DeemedHoursPerWeek) / (_za.DaysPerWeek > 0m ? _za.DaysPerWeek : ZaBcea.UsualDaysPerWeek);

        private void Earnings()
        {
            ZaPayEntries entries = _input.Entries;
            if (_hourly)
            {
                Add(ZaIrp5Codes.Salary, ZaPayItemKind.Wages, ZaPayItemNames.Wages, Cents(entries.OrdinaryHours * _rate), entries.OrdinaryHours, _rate);
            }
            else
            {
                Add(ZaIrp5Codes.Salary, ZaPayItemKind.Salary, ZaPayItemNames.Salary, ForDaysEmployed(_fullSalary));
                if (entries.DaysWithoutPay != 0m)
                {
                    decimal less = Cents(entries.DaysWithoutPay * ZaBcea.DayRate(_fullSalary, _input.Frequency, _za.DaysPerWeek));
                    Add(ZaIrp5Codes.Salary, ZaPayItemKind.DaysWithoutPay, ZaPayItemNames.DaysWithoutPay, -less);
                }
            }

            ZaBceaRates bcea = _rates.Bcea;
            if (entries.OvertimeHours != 0m)
            {
                decimal overtime = ZaBcea.Overtime(_hourlyRate, entries.OvertimeHours, bcea);
                Add(ZaIrp5Codes.Overtime, ZaPayItemKind.Overtime, ZaPayItemNames.Overtime, overtime, entries.OvertimeHours, Cents(_hourlyRate * bcea.Overtime));
                Note(entries.OvertimeHours == 1m
                        ? Pronoun(ZaPayNotes.OneOvertimeHourHer, ZaPayNotes.OneOvertimeHourHis, ZaPayNotes.OneOvertimeHourTheir)
                        : Pronoun(ZaPayNotes.OvertimeHer, ZaPayNotes.OvertimeHis, ZaPayNotes.OvertimeTheir),
                    Name, Figure(entries.OvertimeHours), Figure(bcea.Overtime), Money(overtime));
            }

            if (entries.SundayHours != 0m)
            {
                decimal multiple = _za.WorksSundays ? bcea.SundayOrdinary : bcea.Sunday;
                decimal sunday = ZaBcea.Sunday(_hourlyRate, entries.SundayHours, _za.WorksSundays, bcea);

                // A salary already pays a Sunday its holder normally works, so only the extra half is added; other Sunday work is paid in full.
                bool inSalary = !_hourly && _za.WorksSundays;
                Add(ZaIrp5Codes.Salary, ZaPayItemKind.Sunday, ZaPayItemNames.Sunday, inSalary ? sunday - Cents(_hourlyRate * entries.SundayHours) : sunday,
                    entries.SundayHours, Cents(_hourlyRate * (inSalary ? multiple - 1m : multiple)));
            }

            if (entries.HolidayHours != 0m)
            {
                decimal holiday = ZaBcea.PublicHoliday(_hourlyRate, entries.HolidayHours, bcea);

                // A salary already pays the public holiday itself, so a salaried employee who works it gets the premium on top.
                Add(ZaIrp5Codes.Salary, ZaPayItemKind.PublicHoliday, ZaPayItemNames.PublicHoliday,
                    _hourly ? holiday : holiday - Cents(_hourlyRate * entries.HolidayHours), entries.HolidayHours,
                    Cents(_hourlyRate * (_hourly ? bcea.PublicHoliday : bcea.PublicHoliday - 1m)));
            }

            if (_hourly && entries.LeaveDays != 0m)
            {
                decimal hours = entries.LeaveDays * HoursPerDay;
                Add(ZaIrp5Codes.Salary, ZaPayItemKind.LeavePay, ZaPayItemNames.LeavePay, Cents(hours * _rate), hours, _rate);
            }

            foreach (ZaFixedAllowance allowance in _za.Allowances.Where(a => a.MonthlyAmount != 0m))
            {
                Allowance(allowance);
            }

            foreach (ZaOneOff oneOff in entries.OneOffs.Where(o => o.Amount != 0m))
            {
                OneOff(oneOff);
            }

            if (entries.LeavePayoutDays != 0m)
            {
                decimal payout = _hourly
                    ? Cents(entries.LeavePayoutDays * HoursPerDay * _rate)
                    : ZaLeave.Payout(entries.LeavePayoutDays, _rate / 12m, _za.DaysPerWeek);
                Add(ZaIrp5Codes.AnnualPayment, ZaPayItemKind.LeavePayout, ZaPayItemNames.LeavePayout, payout);
            }

            // Severance is taxed by SARS's directive, so it stays out of the remuneration the PAYE formula, UIF and SDL work on.
            if (entries.Severance is { Amount: not 0m } severance)
                Add(ZaIrp5Codes.Severance, ZaPayItemKind.Severance, ZaPayItemNames.Severance, severance.Amount, taxable: 0m);
        }

        private void Allowance(ZaFixedAllowance allowance)
        {
            decimal amount = ForDaysEmployed(Cents(allowance.MonthlyAmount * 12m / _periods));
            string name = string.IsNullOrWhiteSpace(allowance.Name) ? DefaultName(allowance.Kind) : allowance.Name;
            switch (allowance.Kind)
            {
                case ZaAllowanceKind.Travel:
                    Add(ZaIrp5Codes.TravelAllowance, ZaPayItemKind.TravelAllowance, name, amount,
                        taxable: ZaAllowances.TravelTaxable(amount, allowance.MostlyBusiness, _rates.Allowances));
                    break;
                case ZaAllowanceKind.CellPhone:
                    Add(ZaIrp5Codes.OtherAllowance, ZaPayItemKind.CellPhoneAllowance, name, amount);
                    break;
                case ZaAllowanceKind.OtherNotTaxable:
                    Add(ZaIrp5Codes.NonTaxableAllowance, ZaPayItemKind.NotTaxableAllowance, name, amount, taxable: 0m);
                    break;
                default:
                    Add(ZaIrp5Codes.OtherAllowance, ZaPayItemKind.OtherAllowance, name, amount);
                    break;
            }
        }

        private static string DefaultName(ZaAllowanceKind kind) => kind switch
        {
            ZaAllowanceKind.Travel => ZaPayItemNames.TravelAllowance,
            ZaAllowanceKind.CellPhone => ZaPayItemNames.CellPhoneAllowance,
            ZaAllowanceKind.OtherNotTaxable => ZaPayItemNames.NotTaxableAllowance,
            _ => ZaPayItemNames.OtherAllowance,
        };

        private void OneOff(ZaOneOff oneOff)
        {
            int covers = oneOff.CoversPeriods;
            switch (oneOff.Kind)
            {
                case ZaOneOffKind.Bonus:
                    Add(ZaIrp5Codes.AnnualPayment, ZaPayItemKind.Bonus, ZaPayItemNames.Bonus, oneOff.Amount);
                    break;
                case ZaOneOffKind.Commission:
                    Add(ZaIrp5Codes.Commission, ZaPayItemKind.Commission, ZaPayItemNames.Commission, oneOff.Amount, covers: covers);
                    break;
                case ZaOneOffKind.BackPay:
                    Add(ZaIrp5Codes.Salary, ZaPayItemKind.BackPay, ZaPayItemNames.BackPay, oneOff.Amount, covers: covers);
                    break;
                case ZaOneOffKind.Advance:
                    Add(ZaIrp5Codes.Salary, ZaPayItemKind.Advance, ZaPayItemNames.Advance, oneOff.Amount, covers: covers);
                    break;
                case ZaOneOffKind.OtherNotTaxable:
                    Add(ZaIrp5Codes.NonTaxableIncome, ZaPayItemKind.NotTaxableAllowance, ZaPayItemNames.OtherNotTaxable, oneOff.Amount, taxable: 0m);
                    break;
                default:
                    Add(ZaIrp5Codes.Salary, ZaPayItemKind.OtherPay, ZaPayItemNames.OtherPay, oneOff.Amount, covers: covers);
                    break;
            }
        }

        /// <summary>A salaried period's usual hours, cut by the same share as the salary when the employee joined or left during it, since ETI counts the hours employed.</summary>
        private decimal SalariedHours()
        {
            decimal fullHours = HoursPerWeek * 52m / _periods;
            decimal share = _fullSalary == 0m ? 1m : ForDaysEmployed(_fullSalary) / _fullSalary;
            return Math.Round(fullHours * share, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>The amount for the calendar days employed in the period, the whole amount when the employee was there on every working day of it.</summary>
        private decimal ForDaysEmployed(decimal amount)
        {
            (DateTime? started, DateTime? ended) = EmployedDates();
            return ZaBcea.ProRata(amount, _input.PeriodStart, _input.PeriodEnd, started, ended);
        }

        /// <summary>The share of the period employed, counted on the same days as the pay, so a period paid in full counts as a whole one.</summary>
        private decimal PeriodPortion()
        {
            (DateTime? started, DateTime? ended) = EmployedDates();
            return ZaBcea.Portion(_input.PeriodStart, _input.PeriodEnd, started, ended);
        }

        private (DateTime? Started, DateTime? Ended) EmployedDates()
        {
            IReadOnlyCollection<DateTime> holidays = _rates.HolidayDates;
            List<DateTime> workingDays = Enumerable.Range(0, (_input.PeriodEnd.Date - _input.PeriodStart.Date).Days + 1)
                .Select(d => _input.PeriodStart.Date.AddDays(d))
                .Where(d => ZaPayDays.IsWorkingDay(d, holidays))
                .ToList();
            DateTime? started = _employee.StartDate;
            DateTime? ended = _employee.EndDate ?? _za.Leaving?.LastDay;

            // A start before the period's first working day, or an end after its last, misses no work, so a weekend at either end costs no pay.
            if (workingDays.Count > 0 && started is { } joined && joined.Date <= workingDays[0])
                started = null;
            if (workingDays.Count > 0 && ended is { } left && left.Date >= workingDays[^1])
                ended = null;

            return (started, ended);
        }

        private void Kilometres()
        {
            if (_input.KilometrePay == 0m)
                return;

            bool travelAllowance = _za.Allowances.Any(a => a.Kind == ZaAllowanceKind.Travel && a.MonthlyAmount != 0m);
            ZaKilometreSplit split = ZaAllowances.Kilometres(_input.KilometresDriven, _input.KilometrePay, travelAllowance, _rates.Allowances);
            if (split.NotTaxable != 0m)
                Add(split.NotTaxableCode, ZaPayItemKind.KilometrePay, ZaPayItemNames.KilometrePay, split.NotTaxable, taxable: 0m, inGross: false);
            if (split.Taxable != 0m)
                Add(ZaIrp5Codes.ReimbursiveTravelTaxed, ZaPayItemKind.KilometrePayTaxed, ZaPayItemNames.KilometrePayTaxed, split.Taxable, inGross: false);
        }

        private void Benefits()
        {
            foreach (ZaStaffLoan loan in _za.Loans.Where(l => l.LentOn.Date <= _input.PeriodStart.Date))
            {
                decimal balance = LoanBalance(loan);
                decimal benefit = ZaFringeBenefits.LoanBenefit(balance, loan.InterestRate, _input.PeriodEnd, _periods, _rates.FringeBenefits);
                if (benefit == 0m)
                    continue;

                Add(ZaIrp5Codes.FringeBenefit, ZaPayItemKind.LoanBenefit, ZaPayItemNames.LoanBenefit, benefit, inGross: false);
                decimal official = ZaFringeBenefits.OfficialRate(_input.PeriodEnd, _rates.FringeBenefits);
                Note(loan.InterestRate == 0m
                        ? Pronoun(ZaPayNotes.InterestFreeLoanHer, ZaPayNotes.InterestFreeLoanHis, ZaPayNotes.InterestFreeLoanTheir)
                        : Pronoun(ZaPayNotes.LowInterestLoanHer, ZaPayNotes.LowInterestLoanHis, ZaPayNotes.LowInterestLoanTheir),
                    Name, Money(balance), Money(benefit), Figure(official * 100m));
            }

            if (_za.CompanyCar is { DeterminedValue: > 0m } car)
            {
                ZaCarBenefit benefit = ZaFringeBenefits.CompanyCar(car, _periods, _rates.FringeBenefits);
                Add(ZaIrp5Codes.CarBenefit, ZaPayItemKind.CarBenefit, ZaPayItemNames.CarBenefit, benefit.Value, taxable: benefit.Taxable, inGross: false);
            }
        }

        /// <summary>The loan's balance at the start of the period: what was lent less every repayment recorded before this pay.</summary>
        private decimal LoanBalance(ZaStaffLoan loan)
        {
            if (_input.LoanBalances != null && _input.LoanBalances.TryGetValue(loan.Id, out decimal given))
                return given;

            decimal repaid = _earlier.SelectMany(l => l.Za!.Recoveries)
                .Where(r => r.Code == ZaRecovery.LoanCode && r.LoanId == loan.Id)
                .Sum(r => r.Amount);
            return Math.Max(0m, loan.Amount - repaid);
        }

        /// <summary>Retirement funds, unions and medical aid: what comes off pay, what the business pays, and the business's part as a taxable benefit.</summary>
        private void Funds()
        {
            decimal salary = _items.Where(i => i.Kind is ZaPayItemKind.Salary or ZaPayItemKind.Wages or ZaPayItemKind.DaysWithoutPay or ZaPayItemKind.LeavePay)
                .Sum(i => i.Amount);
            ZaPayrollSetup setup = _input.Setup;

            foreach (ZaFundMembership membership in _za.Funds)
            {
                ZaFund fund = setup.Fund(membership.FundId) ?? throw new ZaPayrollNotSupportedException(ZaPayRefusals.MissingFund);

                // Medical aid comes from the employee's MedicalAid, which holds the members the credits need, so a scheme among the funds is skipped rather than counted twice.
                if (fund.Kind == ZaFundKind.MedicalAid)
                    continue;

                bool percent = membership.Basis == ZaFundBasis.PercentOfSalary;
                decimal employee = percent ? Cents(membership.Employee / 100m * salary) : AfterLastDay ? 0m : Cents(membership.Employee * 12m / _periods);
                decimal employer = percent ? Cents(membership.Employer / 100m * salary) : AfterLastDay ? 0m : Cents(membership.Employer * 12m / _periods);
                var statutory = new PayrollStatutoryLine
                {
                    Code = ZaStatutoryCodes.CodeFor(fund.Kind),
                    Name = ZaStatutoryCodes.NameFor(fund.Kind),
                    AgencyId = ZaStatutoryCodes.FundAgency(fund.Id),
                    AgencyName = fund.Name,
                    Employee = employee,
                    Employer = employer,
                    Wages = percent ? salary : 0m,
                };

                if (fund.Kind == ZaFundKind.UnionOrCouncil)
                {
                    _union.Add(statutory);

                    // No pay item kind names a union or council benefit, so it goes with the other allowances, which COIDA also leaves out.
                    if (employer != 0m)
                        Add(ZaIrp5Codes.CouncilBenefit, ZaPayItemKind.OtherAllowance, ZaPayItemNames.CouncilBenefit, employer, inGross: false);
                    continue;
                }

                _funds.Add(statutory);
                _retirementContributions += employee + employer;
                if (employer != 0m)
                {
                    (string code, ZaPayItemKind kind, string name) = fund.Kind switch
                    {
                        ZaFundKind.Pension => (ZaIrp5Codes.PensionBenefit, ZaPayItemKind.PensionBenefit, ZaPayItemNames.PensionBenefit),
                        ZaFundKind.Provident => (ZaIrp5Codes.ProvidentBenefit, ZaPayItemKind.ProvidentBenefit, ZaPayItemNames.ProvidentBenefit),
                        _ => (ZaIrp5Codes.AnnuityBenefit, ZaPayItemKind.AnnuityBenefit, ZaPayItemNames.AnnuityBenefit),
                    };
                    Add(code, kind, name, employer, inGross: false);
                }
            }

            if (_za.MedicalAid is { } medical)
            {
                ZaFund fund = setup.Fund(medical.FundId) ?? throw new ZaPayrollNotSupportedException(ZaPayRefusals.MissingFund);
                decimal employer = AfterLastDay ? 0m : Cents(medical.EmployerMonthly * 12m / _periods);
                decimal employee = AfterLastDay ? 0m : Cents(Math.Max(0m, medical.MonthlyContribution - medical.EmployerMonthly) * 12m / _periods);
                _medical = new PayrollStatutoryLine
                {
                    Code = ZaStatutoryCodes.Medical,
                    Name = ZaStatutoryCodes.MedicalName,
                    AgencyId = ZaStatutoryCodes.FundAgency(fund.Id),
                    AgencyName = fund.Name,
                    Employee = employee,
                    Employer = employer,
                };
                if (employer != 0m)
                    Add(ZaIrp5Codes.MedicalBenefit, ZaPayItemKind.MedicalBenefit, ZaPayItemNames.MedicalBenefit, employer, inGross: false);
            }
        }

        /// <summary>Loan repayments, never more than a loan's balance, and never taking the pay below nothing.</summary>
        private List<ZaRecovery> Recoveries(decimal netBeforeRecoveries)
        {
            List<ZaRecovery> recoveries = [];
            decimal room = Math.Max(0m, netBeforeRecoveries);
            foreach (ZaStaffLoan loan in _za.Loans.Where(l => l.LentOn.Date <= _input.PeriodEnd.Date))
            {
                decimal balance = LoanBalance(loan);
                decimal take = Math.Min(room, _input.Entries.RecoverLoan ? balance : Math.Min(loan.RepaymentPerPay, balance));
                if (take <= 0m)
                    continue;

                recoveries.Add(new ZaRecovery { Code = ZaRecovery.LoanCode, LoanId = loan.Id, Name = ZaPayItemNames.LoanRepayment, Amount = take });
                room -= take;
            }

            return recoveries;
        }

        #endregion

        #region PAYE

        private ZaTaxWorking Tax(decimal remuneration)
        {
            ZaIncomeTaxRates rates = _rates.IncomeTax;
            ZaTaxSettings settings = _za.Tax;
            List<ZaIrregular> irregular = _items.Where(i => i.Taxable != 0m).Select(Irregular).OfType<ZaIrregular>().ToList();
            decimal irregularTotal = irregular.Sum(i => i.Amount);
            decimal regular = remuneration - irregularTotal;
            int age = ZaTaxYear.AgeAtYearEnd(_za.DateOfBirth ?? ZaIdNumbers.BirthDate(_za.IdNumber, _input.PayDate), _taxYear);
            int members = !AfterLastDay && _za.MedicalAid is { MonthlyContribution: > 0m } medical ? medical.Members : 0;
            decimal fees = _za.MedicalAid?.MonthlyContribution ?? 0m;
            bool tables = settings.Method == ZaTaxMethod.Tables;
            bool lastOfYear = _input.FinalPeriod || IsLastPayOfTaxYear();

            ZaFinalPeriod? final = tables && lastOfYear ? FinalPeriod(remuneration, regular, irregular, age, members, fees) : null;
            var payeInput = new ZaPayeInput(settings.Method, _periods, age, remuneration, regular, _retirementContributions, irregular, members, fees,
                settings.DirectivePercent, settings.DirectiveAmount, settings.ExtraPerPay, _input.Entries.CasualExempt, final, _portion);
            ZaPayeResult result = ZaPaye.Calculate(payeInput, rates);
            decimal paye = result.Paye;
            decimal adjustment = result.Adjustment;

            if (final != null && adjustment != 0m)
                Note(adjustment > 0m ? ZaPayNotes.FinalPeriodMore : ZaPayNotes.FinalPeriodLess, Name, Money(Math.Abs(adjustment)));

            if (tables && final == null && !_rates.CarriedForward && _earlier.Any(IsOnCarriedForwardTables))
            {
                decimal late = LateTablesCorrection(age, paye - settings.ExtraPerPay);
                paye += late;
                adjustment += late;
            }

            if (tables && _rates.CarriedForward)
                Note(ZaPayNotes.CarriedForward, ZaTaxYear.Label(_taxYear), ZaTaxYear.Label(_taxYear - 1));

            decimal bonus = _items.Where(i => i.Kind == ZaPayItemKind.Bonus).Sum(i => i.Taxable);
            if (tables && bonus > 0m)
            {
                decimal annual = ZaPaye.AnnualEquivalent(result.Balance, _periods, _portion);
                decimal bonusTax = Cents(ZaIncomeTax.AnnualTax(annual + bonus, age, rates) - ZaIncomeTax.AnnualTax(annual, age, rates));
                Note(Pronoun(ZaPayNotes.BonusHer, ZaPayNotes.BonusHis, ZaPayNotes.BonusTheir), Name, Money(bonus), Money(bonusTax));
            }

            return new ZaTaxWorking
            {
                Method = settings.Method,
                PeriodsInYear = _periods,
                PeriodPortion = _portion < 1m ? _portion : null,
                Remuneration = remuneration,
                Irregular = irregularTotal,
                RetirementContributions = _retirementContributions,
                RetirementDeduction = result.RetirementDeduction,
                Balance = result.Balance,
                AnnualEquivalent = result.AnnualEquivalent,
                AnnualTax = result.AnnualTax,
                PeriodTax = result.PeriodTax,
                IrregularTax = result.IrregularTax,
                TaxBeforeCredits = result.TaxBeforeCredits,
                MedicalCredit = result.MedicalCredit,
                AdditionalMedicalCredit = result.AdditionalMedicalCredit,
                MedicalCreditUsed = result.MedicalCreditUsed,
                AdditionalMedicalCreditUsed = result.AdditionalMedicalCreditUsed,
                Adjustment = adjustment,
                Paye = paye,
                DirectiveNumber = settings.Method is ZaTaxMethod.DirectivePercent or ZaTaxMethod.DirectiveAmount ? settings.DirectiveNumber : null,
                FinalPeriod = final != null,
                EditionRevision = _rates.Revision,
                EditionCarriedForward = _rates.CarriedForward,
            };
        }

        /// <summary>A bonus or leave paid out is taxed once a year; anything else marked as covering several pays is taxed as if spread over them.</summary>
        private static ZaIrregular? Irregular(ZaPayItem item) => item.Kind switch
        {
            ZaPayItemKind.Bonus or ZaPayItemKind.LeavePayout => new ZaIrregular(ZaIrregularKind.Annual, item.Taxable, 1),
            _ when item.CoversPeriods > 1 => new ZaIrregular(ZaIrregularKind.Spread, item.Taxable, item.CoversPeriods),
            _ => null,
        };

        private bool IsLastPayOfTaxYear()
        {
            DateTime next = _input.Frequency switch
            {
                PayFrequency.Weekly => _input.PayDate.AddDays(7),
                PayFrequency.Biweekly => _input.PayDate.AddDays(14),
                _ => _input.PayDate.AddMonths(1),
            };
            return ZaTaxYear.For(next) != _taxYear;
        }

        /// <summary>The whole tax period's figures from the earlier lines, the figures from before Argo Books and this pay.</summary>
        private ZaFinalPeriod FinalPeriod(decimal remuneration, decimal regular, IReadOnlyList<ZaIrregular> irregular, int age, int members, decimal fees)
        {
            ZaIncomeTaxRates rates = _rates.IncomeTax;
            decimal balance = Math.Max(0m, regular - ZaRetirement.Deduction(_retirementContributions, remuneration, _periods, rates));
            decimal credits = ZaMedicalCredits.PeriodCredit(members, _periods, rates)
                              + ZaMedicalCredits.PeriodAdditionalCredit(age, members, fees, _periods, rates);
            BeforeArgoFigures before = BeforeArgo();

            List<decimal> annual = [.. _earlier.Select(l => l.Za!.Tax.Irregular).Where(a => a != 0m), .. irregular.Select(i => i.Amount)];
            if (before.Annual != 0m)
                annual.Add(before.Annual);

            return new ZaFinalPeriod(
                _earlier.Sum(l => l.Za!.Tax.Balance) + balance + before.Balance,
                annual,
                PeriodsWorkedBefore() + _portion + before.Periods,
                _earlier.Sum(l => l.Za!.Tax.MedicalCredit + l.Za.Tax.AdditionalMedicalCredit) + credits + before.Credits,
                _earlier.Sum(l => Taken(l.Za!.Tax)) + before.Paye);
        }

        /// <summary>The PAYE a line took without the employee's voluntary extra, so the year's final figure never hands an extra back.</summary>
        private static decimal Taken(ZaTaxWorking tax) => tax.TaxBeforeCredits - tax.MedicalCreditUsed - tax.AdditionalMedicalCreditUsed + tax.Adjustment;

        private sealed record BeforeArgoFigures(decimal Balance, decimal Annual, int Periods, decimal Credits, decimal Paye);

        /// <summary>This tax year's figures from before payroll moved to Argo Books, read from their IRP5 codes.</summary>
        private BeforeArgoFigures BeforeArgo()
        {
            if (_za.BeforeArgo is not { } before || before.TaxYear != _taxYear)
                return new BeforeArgoFigures(0m, 0m, 0, 0m, 0m);

            Dictionary<string, decimal> codes = before.ByCode;
            decimal Code(string code) => codes.GetValueOrDefault(code);
            bool hasTaxablePart = codes.ContainsKey(ZaIrp5Codes.TaxableAllowancePart);
            string[] notRegular =
            [
                ZaIrp5Codes.AnnualPayment, ZaIrp5Codes.GrossNonTaxable, ZaIrp5Codes.GrossTaxable, ZaIrp5Codes.ReimbursiveTravel,
                ZaIrp5Codes.Severance, ZaIrp5Codes.TravelAllowance, ZaIrp5Codes.CarBenefit,
            ];
            decimal regular = codes
                .Where(c => c.Key.Length == 4 && c.Key[0] == '3' && c.Key[1] is '6' or '7' or '8')
                .Where(c => !notRegular.Contains(c.Key) && !ZaIrp5Codes.IsNonTaxable(c.Key))
                .Sum(c => c.Value);

            // 4582 is the taxed part of a travel allowance and company car, which the inclusion rates give when it wasn't typed.
            regular += hasTaxablePart
                ? Code(ZaIrp5Codes.TaxableAllowancePart)
                : Code(ZaIrp5Codes.TravelAllowance) * _rates.Allowances.TravelInclusion + Code(ZaIrp5Codes.CarBenefit) * _rates.FringeBenefits.CarInclusion;

            decimal annual = Code(ZaIrp5Codes.AnnualPayment);
            ZaIncomeTaxRates rates = _rates.IncomeTax;
            decimal contributions = Code(ZaIrp5Codes.PensionContributions) + Code(ZaIrp5Codes.ProvidentContributions) + Code(ZaIrp5Codes.AnnuityContributions);
            decimal limit = Math.Min(rates.RetirementRate * (regular + annual), rates.RetirementCap * before.PeriodsPaid / _periods);
            decimal deduction = Math.Max(0m, Math.Min(contributions, limit));
            return new BeforeArgoFigures(Math.Max(0m, regular - deduction), annual, before.PeriodsPaid,
                before.MedicalCredit + before.AdditionalMedicalCredit, before.Paye);
        }

        private bool IsOnCarriedForwardTables(PayRunLine line)
        {
            ZaTaxWorking tax = line.Za!.Tax;
            return tax.EditionCarriedForward
                   || _input.EarlierEditions.Any(e => e.CarriedForward && e.EditionId == _rates.EditionId && e.Revision == tax.EditionRevision);
        }

        /// <summary>The change to this pay's PAYE that settles the year's earlier pays on last year's tables: an over-deduction is given back now, an under-deduction is spread over the pays left.</summary>
        private decimal LateTablesCorrection(int age, decimal payeBeforeExtra)
        {
            decimal difference = ZaPaye.Rework(_earlier.Select(l => l.Za!.Tax).ToList(), age, _rates.IncomeTax);
            if (difference < 0m)
            {
                decimal giveBack = Math.Min(-difference, Math.Max(0m, payeBeforeExtra));
                if (giveBack == 0m)
                    return 0m;

                if (giveBack == -difference)
                    Note(ZaPayNotes.LateTablesRefund, Name, Money(giveBack));
                else
                    Note(ZaPayNotes.LateTablesPartRefund, Name, Money(-difference), Money(giveBack));
                return -giveBack;
            }

            if (difference > 0m)
            {
                int left = Math.Max(1, _periods - PeriodNumber() + 1);
                decimal take = Cents(difference / left);
                Note(ZaPayNotes.LateTablesMore, Name, Money(difference), Money(take));
                return take;
            }

            return 0m;
        }

        #endregion

        #region UIF, hours and minimum wage

        private ZaUifLine Uif(decimal remuneration)
        {
            ZaUifRates rates = _rates.Uif;
            decimal uifBase = ZaUif.Base(_items, remuneration);
            decimal cappedEarlier = _input.EarlierThisMonth.Where(l => l.EmployeeId == _employee.Id && l.Za != null).Sum(l => l.Za!.UifCapped);

            // The 24-hour test is of the employment, so it reads the usual hours a month; usual hours left unset count as enough.
            decimal usualHours = ZaBcea.MonthlyHours(HoursPerWeek);
            decimal monthHours = usualHours > 0m ? usualHours : rates.MinimumMonthlyHours;
            ZaUifLine uif = ZaUif.ForLine(uifBase, cappedEarlier, _za.Uif.Contributes, monthHours, _input.PayDate, rates);

            if (_za.Uif.Contributes && usualHours > 0m && usualHours < rates.MinimumMonthlyHours)
            {
                Note(ZaPayNotes.UnderUifHours, Name, Figure(rates.MinimumMonthlyHours));
            }
            else if (_za.Uif.Contributes && uif.Capped < uifBase)
            {
                decimal ceiling = rates.MonthlyCeiling.At(_input.PayDate);
                Note(ZaPayNotes.UifCeilingOne, Money(Cents(ceiling * rates.EmployeeRate)), Name, MoneyFormat.Number(ceiling, Currency, 0));
            }

            return uif;
        }

        private void MinimumWage()
        {
            ZaWageMeasure measure = _za.Minimum;

            // An own measure with no rate typed means no minimum wage applies, so the Employment Tax Incentive's own floor decides instead.
            if (measure is { Kind: ZaWageMeasureKind.Own, OwnHourly: <= 0m })
                return;

            decimal hourly = _hourly ? _rate : ZaMinimumWage.OrdinaryHourly(_employee, _fullSalary, _input.Frequency);
            if (!ZaMinimumWage.IsBelow(hourly, measure, _input.PeriodEnd, _rates.MinimumWage))
                return;

            _belowMinimumWage = true;
            decimal minimum = ZaMinimumWage.MinimumFor(measure, _input.PeriodEnd, _rates.MinimumWage);
            string format = measure.Kind switch
            {
                ZaWageMeasureKind.PublicWorks => ZaPayNotes.BelowPublicWorksMinimum,
                ZaWageMeasureKind.Own => ZaPayNotes.BelowOwnMinimum,
                _ => ZaPayNotes.BelowNationalMinimum,
            };
            Note(format, Name, Money(hourly), Money(minimum));
        }

        /// <summary>The employee's pays this tax year before this one, a reversal taking away the pay it voids.</summary>
        private int NetPays() => _earlier.Sum(l => IsReversal(l) ? -1 : 1);

        /// <summary>The pay periods worked on the employee's earlier pays this tax year, a part period as its share and a reversal taking away the pay it voids.</summary>
        private decimal PeriodsWorkedBefore() => _earlier.Sum(l => (IsReversal(l) ? -1m : 1m) * (l.Za!.Tax.PeriodPortion ?? 1m));

        private static bool IsReversal(PayRunLine line) => line.GrossPay < 0m || line.Za!.Tax.Remuneration < 0m;

        private int PeriodNumber()
        {
            int before = _za.BeforeArgo is { } figures && figures.TaxYear == _taxYear ? figures.PeriodsPaid : 0;
            return before + NetPays() + (AfterLastDay ? 0 : 1);
        }

        #endregion

        #region Helpers

        private const string Currency = "ZAR";

        private PayrollStatutoryLine Sars(string code, string name, decimal employee, decimal employer, decimal wages) => new()
        {
            Code = code,
            Name = name,
            AgencyId = ZaStatutoryCodes.SarsAgency,
            AgencyName = ZaStatutoryCodes.SarsName,
            Employee = employee,
            Employer = employer,
            Wages = wages,
        };

        private void Add(
            string code, ZaPayItemKind kind, string name, decimal amount, decimal hours = 0m, decimal rate = 0m, decimal? taxable = null,
            bool inGross = true, int covers = 0)
        {
            if (amount == 0m)
                return;

            _items.Add(new ZaPayItem
            {
                Code = code,
                Kind = kind,
                Name = name,
                Hours = hours,
                Rate = rate,
                Amount = amount,
                Taxable = taxable ?? amount,
                InGross = inGross,
                CoversPeriods = covers,
            });
        }

        private void Note(string format, params object[] args) => _notes.Add(new ZaPayNote(format, args));

        /// <summary>The sentence for the employee's pronoun, which a valid SA ID number gives in its seventh to tenth digits: under 5000 is a woman.</summary>
        private string Pronoun(string her, string his, string their)
        {
            string id = _za.IdNumber?.Trim() ?? string.Empty;
            if (_za.Identity != ZaIdentityKind.SaId || !ZaIdNumbers.IsValidIdNumber(id))
                return their;

            return id[6] < '5' ? her : his;
        }

        private static string Money(decimal amount) => MoneyFormat.Number(amount, Currency);

        private static string Figure(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        #endregion
    }
}

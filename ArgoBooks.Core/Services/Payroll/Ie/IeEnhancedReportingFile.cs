using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

public enum IeErrProblemKind
{
    NoEmployerNumber,
    EmployerNumber,
    AgentTain,
    RunReference,
    Empty,
    Ppsn,
    EmploymentId,
    EmployerReference,
    DateOfBirth,
    Address,
    Name,
    NameCharacters,
    LineItemId,
    NoSubCategory,
}

/// <summary>Something that stops the Enhanced Reporting file being written, with the employee it is about when there is one.</summary>
public sealed record IeErrProblem(IeErrProblemKind Kind, string? EmployeeId, IReadOnlyList<object> Args);

/// <summary>One expense or benefit as Revenue's Enhanced Reporting file carries it, with the full PPSN.</summary>
public sealed record IeErrLine(string EmployeeId, string Name)
{
    public string LineItemId { get; init; } = string.Empty;

    /// <summary>The item this one amends, sent as previousLineItemID.</summary>
    public string? PreviousLineItemId { get; init; }

    public string Ppsn { get; init; } = string.Empty;

    public string EmploymentId { get; init; } = string.Empty;

    public string? EmployerReference { get; init; }

    public string FirstName { get; init; } = string.Empty;

    public string FamilyName { get; init; } = string.Empty;

    public IReadOnlyList<string> AddressLines { get; init; } = [];

    public string County { get; init; } = string.Empty;

    public string Eircode { get; init; } = string.Empty;

    public string CountryCode { get; init; } = string.Empty;

    public DateTime? DateOfBirth { get; init; }

    /// <summary>TRAVEL_AND_SUBSISTENCE, REMOTE_WORKING_DAILY_ALLOWANCE or SMALL_BENEFITS_EXEMPTION.</summary>
    public string Category { get; init; } = string.Empty;

    /// <summary>Revenue's travel and subsistence sub-category; null for the other categories.</summary>
    public string? SubCategory { get; init; }

    public DateTime PaymentDate { get; init; }

    /// <summary>The days a remote working allowance covers; null when the item counts none.</summary>
    public int? Days { get; init; }

    public decimal Amount { get; init; }

    /// <summary>What the item is, as entered: the Other pay or small benefit description.</summary>
    public string Description { get; init; } = string.Empty;

    internal string Key { get; init; } = string.Empty;
}

/// <summary>One Enhanced Reporting file: the month's or the payment date's items, or a correction of them.</summary>
public sealed record IeErrSubmission(int TaxYear, string EmployerRegistrationNumber, string RunReference, int FileNumber, DateTime? Month, DateTime? PaymentDate, DateTime MadeAt)
{
    public string SubmissionId => $"{RunReference}-{FileNumber.ToString(CultureInfo.InvariantCulture)}";

    public string SoftwareVersion { get; init; } = string.Empty;

    public string? AgentTain { get; init; }

    public IReadOnlyList<IeErrLine> Items { get; init; } = [];

    public IReadOnlyList<string> LineItemIdsToDelete { get; init; } = [];

    /// <summary>A file after one already sent for the same month or payment date.</summary>
    public bool IsCorrection => FileNumber > 1;

    public decimal Total => Items.Sum(i => i.Amount);

    /// <summary>Such as EnhancedReporting-1234567FA-ERR-2027-01-1.json.</summary>
    public string FileName => $"EnhancedReporting-{EmployerRegistrationNumber}-{SubmissionId}.json";
}

/// <summary>A month or payment date that has Enhanced Reporting items or files, for the Revenue submissions window.</summary>
public sealed record IeErrPeriod(DateTime? Month, DateTime? PaymentDate, string RunReference, DateTime DueBy)
{
    /// <summary>The latest file made for it, sent or not.</summary>
    public IeErrFile? LastFile { get; init; }

    /// <summary>Whether items are still to go to Revenue: nothing sent yet, or something changed since.</summary>
    public bool HasChanges { get; init; }
}

/// <summary>Revenue's Enhanced Reporting upload for ROS: small benefits, remote working daily allowance and tax-free travel and subsistence, monthly or on each payment date (design 6.5).</summary>
public static class IeEnhancedReportingFile
{
    public const string RequestType = "EnhancedReportingSubmission";

    public const string TravelAndSubsistence = "TRAVEL_AND_SUBSISTENCE";

    public const string RemoteWorking = "REMOTE_WORKING_DAILY_ALLOWANCE";

    public const string SmallBenefits = "SMALL_BENEFITS_EXEMPTION";

    /// <summary>{0} the month and year, or the payment date.</summary>
    public const string LabelSentence = "Enhanced reporting, {0}";

    public const string RunReferenceSentence = "The Enhanced Reporting reference {0} doesn't fit Revenue's file, which takes up to 50 letters, digits, underscores and hyphens.";

    public const string EmptySentence = "The file has no items and nothing to delete.";

    /// <summary>{1} the payment date.</summary>
    public const string NoSubCategorySentence = "{0}'s travel and subsistence paid on {1} has no Enhanced Reporting category. Revenue's file needs one.";

    /// <summary>The file the month, or the payment date when setup reports on each one, needs next; null when there is nothing to send or nothing changed since the last file sent.</summary>
    /// <param name="day">A day in the month, or the payment date.</param>
    /// <param name="madeAt">When the file is made, in Irish time.</param>
    public static IeErrSubmission? For(CompanyData data, DateTime day, IePayrollRateTable rates, DateTime madeAt, string softwareVersion)
    {
        IePayrollSetup? setup = data.Settings.Company.IePayroll;
        bool monthly = (setup?.ErrTiming ?? IeErrTiming.Monthly) == IeErrTiming.Monthly;
        DateTime? month = monthly ? new DateTime(day.Year, day.Month, 1) : null;
        DateTime? paymentDate = monthly ? null : day.Date;
        string reference = RunReference(month, paymentDate);

        List<IeErrLine> current = Current(data, rates, d => monthly ? d.Year == day.Year && d.Month == day.Month : d.Date == day.Date);
        List<IeErrFile> sent = [.. FilesFor(data, reference).Where(f => f.SentAt != null)];
        int number = 1 + sent.Select(f => NumberOf(f.SubmissionId, reference)).DefaultIfEmpty(0).Max();
        Dictionary<string, IeErrItem> held = Held(sent);

        var items = new List<IeErrLine>();
        foreach (IeErrLine line in current)
        {
            if (!held.TryGetValue(line.Key, out IeErrItem? before))
                items.Add(line);
            else if (Differs(before, line))
                items.Add(line with { PreviousLineItemId = before.LineItemId });
        }
        HashSet<string> keys = [.. current.Select(l => l.Key)];
        List<string> deletes = [.. held.Values.Where(h => !keys.Contains(h.Key)).Select(h => h.LineItemId)];
        if (items.Count == 0 && deletes.Count == 0)
            return null;

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        List<IeErrLine> numbered = [.. items.Select(item =>
        {
            string employment = item.Ppsn.Length > 0 || string.IsNullOrWhiteSpace(item.EmployerReference) ? item.EmploymentId : item.EmployerReference.Trim();
            int k = counts[employment] = counts.GetValueOrDefault(employment) + 1;
            return item with { LineItemId = string.Create(CultureInfo.InvariantCulture, $"{reference}-{employment}-{k}-{number}") };
        })];

        return new IeErrSubmission(day.Year, IeIds.Normalize(setup?.EmployerRegistrationNumber), reference, number, month, paymentDate, madeAt)
        {
            SoftwareVersion = softwareVersion,
            AgentTain = string.IsNullOrWhiteSpace(setup?.AgentTain) ? null : IeIds.Normalize(setup.AgentTain),
            Items = numbered,
            LineItemIdsToDelete = deletes,
        };
    }

    /// <summary>The months, or payment dates, of the tax year with items or files, each with its due date and whether something is still to send.</summary>
    public static IReadOnlyList<IeErrPeriod> Periods(CompanyData data, int taxYear, IePayrollRateTable rates, DateTime madeAt)
    {
        bool monthly = (data.Settings.Company.IePayroll?.ErrTiming ?? IeErrTiming.Monthly) == IeErrTiming.Monthly;
        IEnumerable<DateTime> days = Current(data, rates, d => d.Year == taxYear).Select(l => l.PaymentDate)
            .Concat((data.IePayrollFilings?.ErrFiles ?? []).Select(f => f.Month ?? f.PaymentDate ?? default).Where(d => d.Year == taxYear));
        return
        [
            .. days.Select(d => monthly ? new DateTime(d.Year, d.Month, 1) : d.Date).Distinct().Order().Select(d =>
            {
                DateTime? month = monthly ? d : null;
                DateTime? paymentDate = monthly ? null : d;
                string reference = RunReference(month, paymentDate);
                return new IeErrPeriod(month, paymentDate, reference, DueBy(month, paymentDate, rates.Deadlines))
                {
                    LastFile = FilesFor(data, reference).LastOrDefault(),
                    HasChanges = For(data, d, rates, madeAt, string.Empty) != null,
                };
            }),
        ];
    }

    /// <summary>A month's items are due by the 14th of the next month; a payment date's on or before that date.</summary>
    public static DateTime DueBy(DateTime? month, DateTime? paymentDate, IeDeadlines deadlines)
    {
        if (paymentDate is { } date)
            return date.Date;
        DateTime next = month!.Value.AddMonths(1);
        return new DateTime(next.Year, next.Month, Math.Min(deadlines.EnhancedReportingDay, DateTime.DaysInMonth(next.Year, next.Month)));
    }

    /// <summary>Such as ERR-2027-01 for a month or ERR-2027-01-29 for a payment date.</summary>
    public static string RunReference(DateTime? month, DateTime? paymentDate) =>
        paymentDate is { } date
            ? "ERR-" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "ERR-" + month!.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static IReadOnlyList<IeErrProblem> Problems(IeErrSubmission submission)
    {
        var problems = new List<IeErrProblem>();
        if (submission.EmployerRegistrationNumber.Length == 0)
            problems.Add(new IeErrProblem(IeErrProblemKind.NoEmployerNumber, null, []));
        else if (!IeIds.IsEmployerNumber(submission.EmployerRegistrationNumber))
            problems.Add(new IeErrProblem(IeErrProblemKind.EmployerNumber, null, [submission.EmployerRegistrationNumber]));
        if (submission.AgentTain != null && !IeFileText.IsTain(submission.AgentTain))
            problems.Add(new IeErrProblem(IeErrProblemKind.AgentTain, null, [submission.AgentTain]));
        if (!IeFileText.IsReference(submission.SubmissionId, 50))
            problems.Add(new IeErrProblem(IeErrProblemKind.RunReference, null, [submission.RunReference]));
        if (submission.Items.Count == 0 && submission.LineItemIdsToDelete.Count == 0)
            problems.Add(new IeErrProblem(IeErrProblemKind.Empty, null, []));

        foreach (IeErrLine item in submission.Items)
        {
            if (item.Ppsn.Length > 0)
            {
                if (!IeIds.IsPpsn(item.Ppsn))
                    problems.Add(new IeErrProblem(IeErrProblemKind.Ppsn, item.EmployeeId, [item.Name]));
                if (!IeIds.IsEmploymentId(item.EmploymentId))
                    problems.Add(new IeErrProblem(IeErrProblemKind.EmploymentId, item.EmployeeId, [item.Name]));
            }
            else
            {
                if (item.EmployerReference is not { Length: > 0 and <= 50 })
                    problems.Add(new IeErrProblem(IeErrProblemKind.EmployerReference, item.EmployeeId, [item.Name]));
                if (item.DateOfBirth == null)
                    problems.Add(new IeErrProblem(IeErrProblemKind.DateOfBirth, item.EmployeeId, [item.Name]));
                if (item.AddressLines.Count == 0)
                    problems.Add(new IeErrProblem(IeErrProblemKind.Address, item.EmployeeId, [item.Name]));
            }

            if (item.FirstName.Length == 0 || item.FamilyName.Length == 0)
                problems.Add(new IeErrProblem(IeErrProblemKind.Name, item.EmployeeId, [item.Name]));
            else if (!NameFits(item.FirstName) || !NameFits(item.FamilyName))
                problems.Add(new IeErrProblem(IeErrProblemKind.NameCharacters, item.EmployeeId, [item.Name]));
            if (!IeFileText.IsReference(item.LineItemId, 50))
                problems.Add(new IeErrProblem(IeErrProblemKind.LineItemId, item.EmployeeId, [item.Name, item.LineItemId]));
            if (item.Category == TravelAndSubsistence && item.SubCategory == null)
                problems.Add(new IeErrProblem(IeErrProblemKind.NoSubCategory, item.EmployeeId, [item.Name, item.PaymentDate.Date]));
        }

        return problems;
    }

    /// <summary>The English sentence for a problem, with {0} and on for its arguments.</summary>
    public static string Sentence(IeErrProblem problem) => problem.Kind switch
    {
        IeErrProblemKind.NoEmployerNumber => IeRpnFiles.NoEmployerNumberSentence,
        IeErrProblemKind.EmployerNumber => IeRpnFiles.EmployerNumberSentence,
        IeErrProblemKind.AgentTain => IeRpnFiles.AgentTainSentence,
        IeErrProblemKind.RunReference => RunReferenceSentence,
        IeErrProblemKind.Empty => EmptySentence,
        IeErrProblemKind.Ppsn => IeRpnFiles.PpsnSentence,
        IeErrProblemKind.EmploymentId => IeRpnFiles.EmploymentIdSentence,
        IeErrProblemKind.EmployerReference => IePayrollSubmissionFile.EmployerReferenceSentence,
        IeErrProblemKind.DateOfBirth => IePayrollSubmissionFile.DateOfBirthSentence,
        IeErrProblemKind.Address => IePayrollSubmissionFile.AddressSentence,
        IeErrProblemKind.Name => IeRpnFiles.NameSentence,
        IeErrProblemKind.NameCharacters => IeRpnFiles.NameCharactersSentence,
        IeErrProblemKind.LineItemId => IePayrollSubmissionFile.LineItemIdSentence,
        IeErrProblemKind.NoSubCategory => NoSubCategorySentence,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    /// <summary>The file's JSON, in the envelope of Revenue's Enhanced Reporting screen upload examples.</summary>
    /// <exception cref="ArgumentException">The submission has problems.</exception>
    public static string Write(IeErrSubmission submission)
    {
        if (Problems(submission).FirstOrDefault() is { } problem)
            throw new ArgumentException("The Enhanced Reporting file can't be written: " + problem.Kind, nameof(submission));

        var body = new JsonObject();
        if (submission.Items.Count > 0 || submission.LineItemIdsToDelete.Count == 0)
            body["expensesBenefits"] = new JsonArray([.. submission.Items.Select(ItemJson)]);
        if (submission.LineItemIdsToDelete.Count > 0)
            body["lineItemIDsToDelete"] = new JsonArray([.. submission.LineItemIdsToDelete.Select(id => (JsonNode)new JsonObject { ["lineItem"] = id })]);

        var root = new JsonObject
        {
            ["requestType"] = RequestType,
            ["employerRegistrationNumber"] = submission.EmployerRegistrationNumber,
        };
        if (submission.AgentTain != null)
            root["agentTain"] = submission.AgentTain;
        root["taxYear"] = submission.TaxYear;
        root["softwareUsed"] = IeFileText.SoftwareUsed;
        root["softwareVersion"] = submission.SoftwareVersion;
        root["enhancedReportingRunReference"] = submission.RunReference;
        root["submissionID"] = submission.SubmissionId;
        root["requestBody"] = body;
        return IeFileText.Write(root);
    }

    /// <summary>The file as UTF-8 without a byte order mark, as ROS reads it.</summary>
    public static byte[] Bytes(IeErrSubmission submission) => IeFileText.Bytes(Write(submission));

    /// <summary>Logs the downloaded file in the filing records with the items it sends, replacing an earlier file for the same month or date not yet sent.</summary>
    public static IeFilingChange Record(CompanyData data, IeErrSubmission submission) =>
        IeFilingChange.Make(data, [], records =>
        {
            records.ErrFiles.RemoveAll(f => f.SentAt == null && Reference(f) == submission.RunReference);
            records.ErrFiles.Add(new IeErrFile
            {
                Month = submission.Month,
                PaymentDate = submission.PaymentDate,
                SubmissionId = submission.SubmissionId,
                FileName = submission.FileName,
                MadeAt = submission.MadeAt,
                Items = [.. submission.Items.Select(i => new IeErrItem
                {
                    LineItemId = i.LineItemId,
                    Key = i.Key,
                    EmployeeId = i.EmployeeId,
                    Ppsn = i.Ppsn,
                    EmploymentId = i.EmploymentId,
                    Category = i.Category,
                    SubCategory = i.SubCategory,
                    PaymentDate = i.PaymentDate.Date,
                    Days = i.Days ?? 0,
                    Amount = i.Amount,
                })],
                LineItemIdsToDelete = [.. submission.LineItemIdsToDelete],
            });
        }, errFile: records => records.ErrFiles.LastOrDefault(f => f.SubmissionId == submission.SubmissionId));

    /// <summary>Marks the file as uploaded in ROS, so a later change goes as a correction of it.</summary>
    /// <param name="sentAt">When it was sent, in Irish time.</param>
    /// <exception cref="ArgumentException">The file isn't in the filing records.</exception>
    public static IeFilingChange MarkSent(CompanyData data, string submissionId, DateTime sentAt)
    {
        if (data.IePayrollFilings?.ErrFiles.Any(f => f.SubmissionId == submissionId) != true)
            throw new ArgumentException("The Enhanced Reporting file isn't in the filing records.", nameof(submissionId));

        return IeFilingChange.Make(data, [], records =>
        {
            int at = records.ErrFiles.FindIndex(f => f.SubmissionId == submissionId);
            records.ErrFiles[at] = records.ErrFiles[at] with { SentAt = records.ErrFiles[at].SentAt ?? sentAt };
        }, errFile: records => records.ErrFiles.FirstOrDefault(f => f.SubmissionId == submissionId));
    }

    /// <summary>The files made for a month or payment date, in the order they were numbered.</summary>
    public static IReadOnlyList<IeErrFile> FilesFor(CompanyData data, string reference) =>
        [.. (data.IePayrollFilings?.ErrFiles ?? []).Where(f => Reference(f) == reference).OrderBy(f => NumberOf(f.SubmissionId, reference))];

    /// <summary>Revenue's sub-category code for a travel and subsistence category.</summary>
    public static string SubCategoryName(IeTravelCategory category) => category switch
    {
        IeTravelCategory.TravelVouched => "TRAVEL_VOUCHED",
        IeTravelCategory.TravelUnvouched => "TRAVEL_UNVOUCHED",
        IeTravelCategory.SubsistenceVouched => "SUBSISTENCE_VOUCHED",
        IeTravelCategory.SubsistenceUnvouched => "SUBSISTENCE_UNVOUCHED",
        IeTravelCategory.SiteBasedEmployees => "SITE_BASED_EMPLOYEES",
        IeTravelCategory.EmergencyTravel => "EMERGENCY_TRAVEL",
        IeTravelCategory.EatingOnSite => "EATING_ON_SITE",
        _ => "ADVANCE_PAYMENT",
    };

    // The pay runs' tax-free Other pay and the employees' tax-free small benefits, each keyed by where it came from so a later file can tell what changed.
    private static List<IeErrLine> Current(CompanyData data, IePayrollRateTable rates, Func<DateTime, bool> inPeriod)
    {
        var items = new List<IeErrLine>();
        foreach (PayRun run in data.PayRuns.Where(r => IePayrollService.Stands(r) && inPeriod(r.PayDate.Date)).OrderBy(r => r.PayDate).ThenBy(r => r.ApprovedAt ?? r.CreatedAt))
        {
            foreach (PayRunLine line in run.Lines.Where(l => l.Ie != null))
            {
                Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
                IReadOnlyList<IeTaxFreeItem> free = IePay.TaxFreeItems(line.Ie!.OtherPay, rates.Benefits);
                for (int i = 0; i < free.Count; i++)
                {
                    IeTaxFreeItem item = free[i];
                    bool remote = item.Kind == IeOtherPayKind.RemoteWorkingDays;
                    int days = (int)Math.Round(item.Days, MidpointRounding.AwayFromZero);
                    items.Add(Line(employee, line.EmployeeId, line.EmployeeName) with
                    {
                        Category = remote ? RemoteWorking : TravelAndSubsistence,
                        SubCategory = remote || item.Category is not { } category ? null : SubCategoryName(category),
                        PaymentDate = run.PayDate.Date,
                        Days = days > 0 ? days : null,
                        Amount = IeFileText.Cents(item.Amount),
                        Description = item.Description,
                        Key = string.Create(CultureInfo.InvariantCulture, $"pay/{run.Id}/{line.EmployeeId}/{i}"),
                    });
                }
            }
        }

        foreach (Employee employee in data.Employees.Where(e => e.Ie is { SmallBenefits.Count: > 0 }))
        {
            List<IeSmallBenefit> benefits = employee.Ie!.SmallBenefits;
            foreach (int year in benefits.Select(b => b.Date.Year).Distinct())
            {
                foreach (IeSmallBenefitCheck check in IeBenefits.SmallBenefits(benefits, year, rates.Benefits).Where(c => c.IsTaxFree && inPeriod(c.Benefit.Date.Date)))
                {
                    DateTime date = check.Benefit.Date.Date;
                    int ordinal = benefits.Where(b => b.Date.Date == date).ToList().IndexOf(check.Benefit) + 1;
                    items.Add(Line(employee, employee.Id, employee.Name) with
                    {
                        Category = SmallBenefits,
                        PaymentDate = date,
                        Amount = IeFileText.Cents(check.Benefit.Amount),
                        Description = check.Benefit.Description,
                        Key = string.Create(CultureInfo.InvariantCulture, $"small/{employee.Id}/{date:yyyy-MM-dd}/{ordinal}"),
                    });
                }
            }
        }

        return [.. items.OrderBy(i => i.PaymentDate)];
    }

    private static IeErrLine Line(Employee? employee, string employeeId, string fallbackName)
    {
        IeEmployee? ie = employee?.Ie;
        string ppsn = IeIds.Normalize(ie?.Ppsn);
        bool linked = ppsn.Length > 0;
        return new IeErrLine(employeeId, employee != null ? IeRpnFiles.NameOf(employee) : fallbackName)
        {
            Ppsn = ppsn,
            EmploymentId = linked ? ie!.EmploymentId.Trim() : string.Empty,
            EmployerReference = string.IsNullOrWhiteSpace(ie?.EmployerReference) ? null : ie.EmployerReference.Trim(),
            FirstName = IeFileText.PlainName(ie?.FirstName),
            FamilyName = IeFileText.PlainName(ie?.FamilyName),
            AddressLines = linked ? [] : [.. (ie?.AddressLines ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).Take(3)],
            County = linked ? string.Empty : (ie?.County ?? string.Empty).Trim(),
            Eircode = linked ? string.Empty : (ie?.Eircode ?? string.Empty).Trim().ToUpperInvariant(),
            CountryCode = linked ? string.Empty : (ie?.Country ?? string.Empty).Trim().ToUpperInvariant(),
            DateOfBirth = linked ? null : ie?.DateOfBirth?.Date,
        };
    }

    // Revenue holds each sent file's items in turn, a later file's deletions and amendments replacing what came before.
    private static Dictionary<string, IeErrItem> Held(IEnumerable<IeErrFile> sent)
    {
        var held = new Dictionary<string, IeErrItem>(StringComparer.Ordinal);
        foreach (IeErrFile file in sent)
        {
            HashSet<string> deleted = [.. file.LineItemIdsToDelete];
            foreach (string key in held.Where(h => deleted.Contains(h.Value.LineItemId)).Select(h => h.Key).ToList())
                held.Remove(key);
            foreach (IeErrItem item in file.Items)
                held[item.Key] = item;
        }
        return held;
    }

    private static bool Differs(IeErrItem sent, IeErrLine now) =>
        sent.Ppsn != now.Ppsn || sent.EmploymentId != now.EmploymentId || sent.Category != now.Category || sent.SubCategory != now.SubCategory
        || sent.PaymentDate.Date != now.PaymentDate.Date || sent.Days != (now.Days ?? 0) || sent.Amount != now.Amount;

    private static string Reference(IeErrFile file) => file.PaymentDate != null || file.Month != null ? RunReference(file.Month, file.PaymentDate) : string.Empty;

    private static int NumberOf(string submissionId, string reference) =>
        submissionId.StartsWith(reference + "-", StringComparison.Ordinal)
        && int.TryParse(submissionId.AsSpan(reference.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;

    private static bool NameFits(string name) => name.Length <= 100 && IeFileText.RevenueNameAllowed(name);

    private static JsonObject ItemJson(IeErrLine item)
    {
        var json = new JsonObject { ["lineItemID"] = item.LineItemId };
        if (item.PreviousLineItemId != null)
            json["previousLineItemID"] = item.PreviousLineItemId;
        if (item.Ppsn.Length > 0)
            json["employeeID"] = new JsonObject { ["employeePpsn"] = item.Ppsn, ["employmentID"] = item.EmploymentId };
        if (item.EmployerReference != null)
            json["employerReference"] = item.EmployerReference;
        json["name"] = new JsonObject { ["firstName"] = item.FirstName, ["familyName"] = item.FamilyName };
        if (item.Ppsn.Length == 0)
        {
            var address = new JsonObject { ["addressLines"] = new JsonArray([.. item.AddressLines.Select(a => (JsonNode)new JsonObject { ["addressLine"] = a })]) };
            if (item.County.Length > 0)
                address["county"] = item.County;
            if (item.Eircode.Length > 0)
                address["eircode"] = item.Eircode;
            if (item.CountryCode.Length > 0)
                address["countryCode"] = item.CountryCode;
            json["address"] = address;
            if (item.DateOfBirth is { } born)
                json["dateOfBirth"] = IeFileText.Date(born);
        }
        json["category"] = item.Category;
        if (item.SubCategory != null)
            json["subCategory"] = item.SubCategory;
        json["paymentDate"] = IeFileText.Date(item.PaymentDate);
        if (item.Days is { } days)
            json["numberOfDays"] = days;
        json["amount"] = IeFileText.Cents(item.Amount);
        return json;
    }
}

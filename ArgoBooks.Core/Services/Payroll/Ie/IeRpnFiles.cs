using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The two RPN request files: the existing employees' Look up RPN and the new employees' New RPN.</summary>
public enum IeRpnFileKind { Lookup, New }

/// <summary>Why an employee is in neither RPN request file.</summary>
public enum IeRpnLeftOutReason { NoPpsn }

/// <summary>One employee in an RPN request file, with the full PPSN the file carries.</summary>
/// <param name="StartDate">The start date a New RPN request registers the job from; null for a payment after leaving in an earlier year, which Revenue takes without one.</param>
/// <param name="LookupId">The PPSN and Employment ID joined by a hyphen, as Look up RPN takes them.</param>
public sealed record IeRpnRequestEmployee(string EmployeeId, string Name, string FirstName, string FamilyName, string Ppsn, string EmploymentId, DateTime? StartDate, string LookupId);

/// <summary>An employee in neither file, with the reason the RPN window gives.</summary>
public sealed record IeRpnLeftOut(string EmployeeId, string Name, IeRpnLeftOutReason Reason);

/// <summary>What the RPN window's two request files carry for one tax year.</summary>
/// <param name="EmployerRegistrationNumber">The setup's number without spaces and in capitals.</param>
/// <param name="MadeAt">When the files are made, which their names and the New RPN request id carry.</param>
public sealed record IeRpnRequest(
    string EmployerRegistrationNumber,
    int TaxYear,
    string SoftwareVersion,
    string? AgentTain,
    DateTime MadeAt,
    IReadOnlyList<IeRpnRequestEmployee> Existing,
    IReadOnlyList<IeRpnRequestEmployee> New,
    IReadOnlyList<IeRpnLeftOut> Neither);

public enum IeRpnFileProblemKind { NoEmployerNumber, EmployerNumber, AgentTain, TaxYear, TooEarly, Ppsn, EmploymentId, Name, NameCharacters, Duplicate }

/// <summary>Why a request file can't be written, with the number, year or employee's name for {0}, and the file it stops (null for both).</summary>
public sealed record IeRpnFileProblem(IeRpnFileProblemKind Kind, string Detail, IeRpnFileKind? File = null);

/// <summary>The RPN request files for ROS's "Request RPNs" upload, in ROS's JSON envelope: Look up RPN for existing employees and New RPN for new ones (design 5.1).</summary>
public static class IeRpnFiles
{
    public const string SoftwareUsed = IeFileText.SoftwareUsed;

    /// <summary>The most employees one New RPN request takes.</summary>
    public const int MaxNewPerFile = 1000;

    /// <summary>The day in December from which Revenue issues next year's RPNs.</summary>
    public const int NextYearFromDay = 7;

    public const string NoPpsnSentence = "No PPSN: emergency tax until they give one.";

    public const string NoEmployerNumberSentence = "Add your employer registration number in payroll setup.";

    public const string EmployerNumberSentence = "The employer registration number {0} doesn't check out. Check it in payroll setup.";

    public const string AgentTainSentence = "The agent TAIN {0} isn't five digits and a letter. Check it in payroll setup.";

    public const string TaxYearSentence = "Revenue doesn't issue RPNs for {0}.";

    public const string TooEarlySentence = "Revenue issues the {0} RPNs from 7 December. Request them then.";

    public const string PpsnSentence = "{0}'s PPSN doesn't check out. Check it in the employee's details.";

    public const string EmploymentIdSentence = "{0} needs an Employment ID of up to 20 letters, digits, underscores and hyphens.";

    public const string NameSentence = "{0} needs a first name and a family name.";

    public const string NameCharactersSentence = "Revenue's files take plain letters and the fadas á, é, í, ó and ú, up to 100 characters. Write {0}'s name as Revenue holds it.";

    public const string DuplicateSentence = "{0} have the same PPSN and Employment ID. Give each employment its own Employment ID.";

    /// <summary>Who goes in which file for the tax year: existing employees in Look up RPN, new ones in New RPN, and anyone without a PPSN in neither.</summary>
    /// <param name="softwareVersion">The app's version, which both files carry.</param>
    /// <param name="paidAfterLeaving">Leavers about to be paid again: someone who left in an earlier year goes in New RPN without a start date, someone who left this year in Look up RPN.</param>
    public static IeRpnRequest For(CompanyData data, int taxYear, DateTime madeAt, string softwareVersion, IEnumerable<string>? paidAfterLeaving = null)
    {
        IePayrollSetup setup = data.Settings.Company.IePayroll ?? new IePayrollSetup();
        HashSet<string> accepted = AcceptedLineItemIds(data);
        HashSet<string> returning = new(paidAfterLeaving ?? [], StringComparer.Ordinal);
        var existing = new List<IeRpnRequestEmployee>();
        var added = new List<IeRpnRequestEmployee>();
        var neither = new List<IeRpnLeftOut>();

        foreach (Employee employee in data.Employees)
        {
            if (employee.Ie is not { } ie || employee.IsArchived && !returning.Contains(employee.Id))
                continue;

            DateTime? lastDay = ie.Leaving?.LastDay ?? employee.EndDate;
            bool leftBefore = lastDay is { } left && left.Date < madeAt.Date;
            if (leftBefore && !returning.Contains(employee.Id))
                continue;

            string ppsn = IeIds.Normalize(ie.Ppsn);
            if (ppsn.Length == 0)
            {
                neither.Add(new IeRpnLeftOut(employee.Id, NameOf(employee), IeRpnLeftOutReason.NoPpsn));
                continue;
            }

            bool hasPayslip = HasAcceptedPayslip(data, employee.Id, accepted);
            if (leftBefore && lastDay!.Value.Year < taxYear)
            {
                added.Add(Entry(employee, ie, ppsn, null, hasPayslip));
            }
            else if (IsExisting(employee, ie, taxYear, hasPayslip))
            {
                existing.Add(Entry(employee, ie, ppsn, employee.StartDate, hasPayslip));
            }
            else
            {
                added.Add(Entry(employee, ie, ppsn, employee.StartDate, hasPayslip));
            }
        }

        string? tain = string.IsNullOrWhiteSpace(setup.AgentTain) ? null : IeIds.Normalize(setup.AgentTain);
        return new IeRpnRequest(IeIds.Normalize(setup.EmployerRegistrationNumber), taxYear, softwareVersion, tain, madeAt, existing, added, neither);
    }

    /// <summary>The tax year to request: the next pay run's once it is in January and it is 7 December or later, otherwise this year.</summary>
    public static int TaxYearFor(DateTime today, DateTime? nextPayDate)
    {
        bool nextYearOut = today.Month == 12 && today.Day >= NextYearFromDay;
        return nextYearOut && nextPayDate is { } payDate && payDate.Year == today.Year + 1 ? payDate.Year : today.Year;
    }

    /// <summary>Whether Revenue has accepted one of the employee's payslips, which means it knows the employment.</summary>
    public static bool HasAcceptedPayslip(CompanyData data, string employeeId) => HasAcceptedPayslip(data, employeeId, AcceptedLineItemIds(data));

    public static IReadOnlyList<IeRpnFileProblem> Problems(IeRpnRequest request)
    {
        var problems = new List<IeRpnFileProblem>();
        if (request.EmployerRegistrationNumber.Length == 0)
            problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.NoEmployerNumber, string.Empty));
        else if (!IeIds.IsEmployerNumber(request.EmployerRegistrationNumber))
            problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.EmployerNumber, request.EmployerRegistrationNumber));

        if (request.AgentTain != null && !IeFileText.IsTain(request.AgentTain))
            problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.AgentTain, request.AgentTain));

        string year = request.TaxYear.ToString(CultureInfo.InvariantCulture);
        if (request.TaxYear is < 2019 or > 2100 || request.TaxYear < request.MadeAt.Year || request.TaxYear > request.MadeAt.Year + 1)
            problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.TaxYear, year));
        else if (request.TaxYear == request.MadeAt.Year + 1 && (request.MadeAt.Month < 12 || request.MadeAt.Day < NextYearFromDay))
            problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.TooEarly, year));

        foreach ((IeRpnFileKind file, IReadOnlyList<IeRpnRequestEmployee> people) in new[] { (IeRpnFileKind.Lookup, request.Existing), (IeRpnFileKind.New, request.New) })
        {
            foreach (IeRpnRequestEmployee person in people)
            {
                if (!IeIds.IsPpsn(person.Ppsn))
                    problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.Ppsn, person.Name, file));
                if (!IeIds.IsEmploymentId(person.EmploymentId))
                    problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.EmploymentId, person.Name, file));
                if (person.FirstName.Length == 0 || person.FamilyName.Length == 0)
                    problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.Name, person.Name, file));
                else if (!NameFits(person.FirstName) || !NameFits(person.FamilyName))
                    problems.Add(new IeRpnFileProblem(IeRpnFileProblemKind.NameCharacters, person.Name, file));
            }
        }

        problems.AddRange(request.Existing.Concat(request.New)
            .GroupBy(p => (p.Ppsn, p.EmploymentId))
            .Where(g => g.Count() > 1)
            .Select(g => new IeRpnFileProblem(IeRpnFileProblemKind.Duplicate, string.Join(", ", g.Select(p => p.Name)))));

        return problems;
    }

    /// <summary>The Look up RPN file for the existing employees.</summary>
    /// <exception cref="ArgumentException">There is no existing employee, or a problem from <see cref="Problems"/> stops this file.</exception>
    public static string WriteLookup(IeRpnRequest request)
    {
        Check(request, IeRpnFileKind.Lookup, request.Existing.Count);
        JsonObject root = Envelope(request, "lookupRPN");
        root["employeeIDs"] = new JsonArray([.. request.Existing.Select(e => (JsonNode?)JsonValue.Create(e.LookupId))]);
        return IeFileText.Write(root);
    }

    /// <summary>How many New RPN files the new employees need, at most 1,000 to a file.</summary>
    public static int NewFileCount(IeRpnRequest request) => (request.New.Count + MaxNewPerFile - 1) / MaxNewPerFile;

    /// <summary>The employees in one of the New RPN files, counted from 1.</summary>
    public static IReadOnlyList<IeRpnRequestEmployee> NewInFile(IeRpnRequest request, int file = 1) =>
        [.. request.New.Skip((file - 1) * MaxNewPerFile).Take(MaxNewPerFile)];

    /// <summary>One New RPN file for the new employees, counted from 1.</summary>
    /// <exception cref="ArgumentException">There is no such file, or a problem from <see cref="Problems"/> stops it.</exception>
    public static string WriteNew(IeRpnRequest request, int file = 1)
    {
        IReadOnlyList<IeRpnRequestEmployee> people = NewInFile(request, file);
        Check(request, IeRpnFileKind.New, file >= 1 ? people.Count : 0);

        var details = new JsonArray();
        foreach (IeRpnRequestEmployee person in people)
        {
            var detail = new JsonObject
            {
                ["employeeID"] = new JsonObject { ["employeePpsn"] = person.Ppsn, ["employmentID"] = person.EmploymentId },
                ["name"] = new JsonObject { ["firstName"] = person.FirstName, ["familyName"] = person.FamilyName },
            };
            if (person.StartDate is { } start)
                detail["employmentStartDate"] = IeFileText.Date(start);
            details.Add(detail);
        }

        JsonObject root = Envelope(request, "createRPN");
        root["requestBody"] = new JsonObject { ["requestId"] = RequestId(request, file), ["newEmployeeDetails"] = details };
        return IeFileText.Write(root);
    }

    /// <summary>The New RPN request id, unique to the minute and file so Revenue doesn't refuse a later request as a repeat.</summary>
    public static string RequestId(IeRpnRequest request, int file = 1) =>
        $"ARGO-{request.MadeAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{file}";

    /// <summary>Such as RPN-request-1234567FA-2027-01-29.json.</summary>
    public static string LookupFileName(IeRpnRequest request) => $"RPN-request-{request.EmployerRegistrationNumber}-{IeFileText.Date(request.MadeAt)}.json";

    /// <summary>Such as RPN-new-1234567FA-2027-01-29.json, with -2 and up for the second and later files.</summary>
    public static string NewFileName(IeRpnRequest request, int file = 1) =>
        $"RPN-new-{request.EmployerRegistrationNumber}-{IeFileText.Date(request.MadeAt)}{(file > 1 ? $"-{file}" : string.Empty)}.json";

    /// <summary>The English sentence for a problem, with {0} for its detail.</summary>
    public static string Sentence(IeRpnFileProblem problem) => problem.Kind switch
    {
        IeRpnFileProblemKind.NoEmployerNumber => NoEmployerNumberSentence,
        IeRpnFileProblemKind.EmployerNumber => EmployerNumberSentence,
        IeRpnFileProblemKind.AgentTain => AgentTainSentence,
        IeRpnFileProblemKind.TaxYear => TaxYearSentence,
        IeRpnFileProblemKind.TooEarly => TooEarlySentence,
        IeRpnFileProblemKind.Ppsn => PpsnSentence,
        IeRpnFileProblemKind.EmploymentId => EmploymentIdSentence,
        IeRpnFileProblemKind.Name => NameSentence,
        IeRpnFileProblemKind.NameCharacters => NameCharactersSentence,
        IeRpnFileProblemKind.Duplicate => DuplicateSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    public static string Sentence(IeRpnLeftOut leftOut) => leftOut.Reason switch
    {
        IeRpnLeftOutReason.NoPpsn => NoPpsnSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(leftOut)),
    };

    /// <summary>The line item ids of payslips Revenue accepted, or that were sent and await a response.</summary>
    internal static HashSet<string> AcceptedLineItemIds(CompanyData data)
    {
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        foreach (IeSubmission submission in data.IePayrollFilings?.Submissions ?? [])
        {
            if (submission.Status is IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted)
                continue;

            List<IeSubmissionMessage> errors = submission.Response?.Errors ?? [];
            if (submission.Status == IeSubmissionStatus.CompletedWithErrors && errors.Any(e => e.LineItemId == null))
                continue;

            HashSet<string?> refused = [.. errors.Select(e => e.LineItemId)];
            accepted.UnionWith(submission.LineItemIds.Where(id => !refused.Contains(id)));
        }

        return accepted;
    }

    internal static bool HasAcceptedPayslip(CompanyData data, string employeeId, HashSet<string> accepted) =>
        accepted.Count > 0 && data.PayRuns.Any(r =>
            r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 }
            && r.Lines.Any(l => l.EmployeeId == employeeId && l.Ie?.LineItemId is { } id && accepted.Contains(id)));

    /// <summary>Revenue already knows the employment when it sent an RPN, accepted a payslip, or the job began before the tax year or was paid by earlier software this year.</summary>
    internal static bool IsExisting(Employee employee, IeEmployee ie, int taxYear, bool hasPayslip) =>
        ie.Rpn != null || hasPayslip || ie.EarlierIn(taxYear) != null
        || employee.StartDate is { } start && start.Date < new DateTime(taxYear, 1, 1);

    internal static string NameOf(Employee employee) =>
        employee.Ie is { } ie && (ie.FirstName.Length > 0 || ie.FamilyName.Length > 0)
            ? $"{ie.FirstName} {ie.FamilyName}".Trim()
            : employee.Name;

    private static IeRpnRequestEmployee Entry(Employee employee, IeEmployee ie, string ppsn, DateTime? start, bool hasPayslip)
    {
        string employmentId = ie.EmploymentId.Trim();
        bool revenueHasNoId = ie.Rpn is { EmploymentId: null or "" } && !hasPayslip;
        string lookupId = $"{ppsn}-{(revenueHasNoId ? string.Empty : employmentId)}";
        return new IeRpnRequestEmployee(employee.Id, NameOf(employee), IeFileText.PlainName(ie.FirstName), IeFileText.PlainName(ie.FamilyName),
            ppsn, employmentId, start?.Date, lookupId);
    }

    private static bool NameFits(string name) => name.Length <= 100 && IeFileText.RevenueNameAllowed(name);

    private static JsonObject Envelope(IeRpnRequest request, string requestType)
    {
        var root = new JsonObject
        {
            ["requestType"] = requestType,
            ["employerRegistrationNumber"] = request.EmployerRegistrationNumber,
            ["taxYear"] = request.TaxYear,
            ["softwareUsed"] = SoftwareUsed,
            ["softwareVersion"] = request.SoftwareVersion,
        };
        if (request.AgentTain != null)
            root["agentTain"] = request.AgentTain;
        return root;
    }

    private static void Check(IeRpnRequest request, IeRpnFileKind file, int people)
    {
        if (people == 0)
            throw new ArgumentException($"The {file} RPN file has nobody in it.", nameof(request));

        IReadOnlyList<IeRpnFileProblem> problems = [.. Problems(request).Where(p => p.File == null || p.File == file)];
        if (problems.Count > 0)
            throw new ArgumentException($"The {file} RPN file can't be written: " + string.Join(", ", problems.Select(p => $"{p.Kind} {p.Detail}")), nameof(request));
    }
}

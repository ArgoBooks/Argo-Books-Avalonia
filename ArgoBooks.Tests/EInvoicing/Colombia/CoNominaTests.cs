using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>The bakery's January nómina electrónica, sent to DIAN through Dataico's payroll API.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class CoNominaTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static decimal Number(JsonNode? node) => node!.GetValue<decimal>();

    private static string Text(JsonNode? node) => node!.GetValue<string>();

    [Fact]
    public void Payload_CarriesEachAccrualAndDeductionAndAddsUpToThePayslip()
    {
        var data = Company();
        var run = Payroll(data);
        var line = run.Lines.Single(l => l.EmployeeId == Andres);
        var document = Document(line.EmployeeId, line.EmployeeName, line.Co!, "NE309", run.Id);

        var body = CoNominaPayload.Build(data, document, production: true, SentAt);

        Assert.Equal(("PRODUCCION", "NE", 309L, "MENSUAL"), (Text(body["env"]), Text(body["prefix"]), body["number"]!.GetValue<long>(), Text(body["periodicity"])));
        Assert.Equal(("01/01/2027", "31/01/2027", "29/01/2027", "29/01/2027 10:42:18"),
            (Text(body["initial-settlement-date"]), Text(body["final-settlement-date"]), Text(body["payment-date"]), Text(body["issue-date"])));
        var employee = body["employee"]!.AsObject();
        Assert.Equal(("Andrés", "Felipe", "Cardona", "Ríos"), (Text(employee["first-name"]), Text(employee["other-names"]), Text(employee["last-name"]), Text(employee["second-last-name"])));
        Assert.Equal(("1036654221", "CEDULA_DE_CIUDADANIA", "TERMINO_INDEFINIDO", "CONSIGNACION_BANCARIA"),
            (Text(employee["identification"]), Text(employee["identification-type"]), Text(employee["contract-type"]), Text(employee["payment-means"])));
        Assert.Equal(("05", "001", "05/02/2024"), (Text(employee["address"]!["department"]), Text(employee["address"]!["city"]), Text(employee["start-date"])));
        Assert.True(employee["transport-help"]!.GetValue<bool>());

        var accruals = body["accruals"]!.AsArray();
        Assert.Equal(["BASICO", "AUXILIO_DE_TRANSPORTE", "HORA_RECARGO_NOCTURNO", "HORA_RECARGO_DIURNA_DF", "CESANTIAS_INTERESES"], accruals.Select(a => Text(a!["code"])));
        var night = accruals.Single(a => Text(a!["code"]) == "HORA_RECARGO_NOCTURNO")!;
        var holiday = accruals.Single(a => Text(a!["code"]) == "HORA_RECARGO_DIURNA_DF")!;
        Assert.Equal((44m, 35m), (Number(night["hours"]), Number(night["percentage"])));
        Assert.Equal((16m, 90m), (Number(holiday["hours"]), Number(holiday["percentage"])));
        Assert.Equal(2_735_556m, accruals.Sum(a => Number(a!["amount"])));
        var deductions = body["deductions"]!.AsArray();
        Assert.Equal([("SALUD", 4m, 88_052m), ("FONDO_PENSION", 4m, 88_052m)], deductions.Select(d => (Text(d!["code"]), Number(d["percentage"]), Number(d["amount"]))));
    }

    [Fact]
    public void Payload_PutsANonSalaryAllowanceApartAndAReplacementCitesTheOriginal()
    {
        var data = Company();
        var run = Payroll(data);
        var line = run.Lines.Single(l => l.EmployeeId == Kevin);
        var original = Document(line.EmployeeId, line.EmployeeName, line.Co!, "NE312", run.Id);
        original.Cune = "cune-ne312";
        data.CoPayrollFilings = new CoPayrollFilingRecords { Documents = [original] };
        var replacement = original with { Number = "NA1", Kind = CoNominaKind.Replace, Adjusts = "NE312", AdjustsCune = "cune-ne312", Cune = string.Empty, Reason = "Cuenta mal digitada." };

        var body = CoNominaPayload.Build(data, replacement, production: true, SentAt);

        var rodamiento = body["accruals"]!.AsArray().Single(a => Text(a!["code"]) == "AUXILIO")!;
        Assert.Equal(250_000m, Number(rodamiento["amount-ns"]));
        Assert.Equal(("NE", 312L, "cune-ne312"), (Text(body["replacement-for"]!["prefix"]), body["replacement-for"]!["number"]!.GetValue<long>(), Text(body["replacement-for"]!["cune"])));
        Assert.Equal("Cuenta mal digitada.", Text(body["notes"]![0]!["text"]));
        Assert.Equal("/payroll-replacements", CoNominaPayload.PathOf(CoNominaKind.Replace));
    }

    [Theory]
    [InlineData(1, null, 180)]
    [InlineData(7, null, 180)]
    [InlineData(6, "2027-03-16", 105)]
    [InlineData(12, "2027-06-30", 180)]
    public void Prima_CountsTheHalfYearsDaysThirtyToAMonth(int month, string? start, int days) =>
        Assert.Equal(days, CoNominaPayload.SemesterDays(new DateTime(2027, month, 20), start == null ? null : DateTime.Parse(start, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public async Task Send_AcceptedByDian_KeepsTheCuneAndXmlAndAnAcceptedReplacementRetiresTheOriginal()
    {
        var data = Company();
        var run = Payroll(data);
        var line = run.Lines.Single(l => l.EmployeeId == Andres);
        var original = Document(line.EmployeeId, line.EmployeeName, line.Co!, "NE309", run.Id);
        data.CoPayrollFilings = new CoPayrollFilingRecords { Documents = [original] };
        var fake = new FakeDataico().On("POST /payroll-entries", NominaAnswer("DIAN_ACEPTADO", "cune-ne309"));

        var status = await new CoNominaSender(fake.Client(), _scope.Clock).SendAsync(data, original);

        Assert.Equal(CoNominaStatus.Accepted, status);
        Assert.Equal(("cune-ne309", "<NominaIndividual/>"), (original.Cune, Encoding.UTF8.GetString(original.Xml!)));
        Assert.Equal(_scope.Clock.Now, original.AcceptedAt);
        Assert.Equal("GET /payroll-entries/NE/309", fake.Requests[0].Call);
        Assert.Equal(Token, fake.Requests[1].Token);

        var replacement = original with { Number = "NA1", Kind = CoNominaKind.Replace, Adjusts = "NE309", AdjustsCune = "cune-ne309", Status = CoNominaStatus.Draft, Cune = string.Empty };
        data.CoPayrollFilings.Documents.Add(replacement);
        fake.On("POST /payroll-replacements", NominaAnswer("DIAN_ACEPTADO", "cune-na1"));
        await new CoNominaSender(fake.Client(), _scope.Clock).SendAsync(data, replacement);

        Assert.Equal((CoNominaStatus.Accepted, CoNominaStatus.Replaced), (replacement.Status, original.Status));
        Assert.Equal("cune-ne309", fake.BodyOf("POST /payroll-replacements")["replacement-for"]!["cune"]!.GetValue<string>());
    }

    [Fact]
    public async Task Send_RefusedUnreachableOrWithoutAKey_SaysWhyAndKeepsTheDocumentToSendAgain()
    {
        var data = Company();
        var run = Payroll(data);
        var line = run.Lines.Single(l => l.EmployeeId == Andres);
        var document = Document(line.EmployeeId, line.EmployeeName, line.Co!, "NE309", run.Id);
        data.CoPayrollFilings = new CoPayrollFilingRecords { Documents = [document] };

        var refused = new FakeDataico().On("POST /payroll-entries", new JsonObject
        {
            ["errors"] = new JsonArray(new JsonObject { ["path"] = "employee.identification", ["error"] = "Regla: NIE041, Rechazo: El documento del trabajador no es válido" })
        }, HttpStatusCode.BadRequest);
        Assert.Equal(CoNominaStatus.Rejected, await new CoNominaSender(refused.Client(), _scope.Clock).SendAsync(data, document));
        Assert.Equal("Regla: NIE041, Rechazo: El documento del trabajador no es válido", document.Problem);

        var down = new FakeDataico().Fail("GET /payroll-entries/NE/309");
        Assert.Equal(CoNominaStatus.Rejected, await new CoNominaSender(down.Client(), _scope.Clock).SendAsync(data, document));
        Assert.Equal(CoNominaSender.Unreachable, document.Problem);

        data.Settings.EInvoicing!.Credentials.DataicoToken = null;
        var none = new FakeDataico();
        await new CoNominaSender(none.Client(), _scope.Clock).SendAsync(data, document);
        Assert.Equal(CoNominaSender.TokenMissing, document.Problem);
        Assert.Empty(none.Requests);
    }

    [Fact]
    public async Task Send_ADocumentDataicoAlreadyHas_IsReadBackInsteadOfSentTwice()
    {
        var data = Company();
        var run = Payroll(data);
        var line = run.Lines.Single(l => l.EmployeeId == Andres);
        var document = Document(line.EmployeeId, line.EmployeeName, line.Co!, "NE309", run.Id);
        data.CoPayrollFilings = new CoPayrollFilingRecords { Documents = [document] };
        var fake = new FakeDataico()
            .On("GET /payroll-entries/NE/309", "{}", HttpStatusCode.NotFound)
            .On("GET /payroll-entries/NE/309", NominaAnswer("DIAN_PENDIENTE"))
            .On("POST /payroll-entries", "{}", HttpStatusCode.SeeOther);

        Assert.Equal(CoNominaStatus.Sent, await new CoNominaSender(fake.Client(), _scope.Clock).SendAsync(data, document));

        var later = new FakeDataico().On("GET /payroll-entries/NE/309", NominaAnswer("DIAN_ACEPTADO"));
        Assert.Equal(CoNominaStatus.Accepted, await new CoNominaSender(later.Client(), _scope.Clock).SendAsync(data, document));
        Assert.Single(fake.To("POST /payroll-entries"));
        Assert.Empty(later.To("POST /payroll-entries"));
    }

    [Fact]
    public async Task TheWindow_SendsTheMonthNumbersEachEmployeeAndSavesFirst()
    {
        var data = Company();
        Payroll(data);
        var fake = new FakeDataico().On("POST /payroll-entries", NominaAnswer("DIAN_ACEPTADO"));
        var saves = 0;
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var window = new CoNominaModalViewModel
            {
                AsOf = new DateTime(2027, 2, 4), Sender = new CoNominaSender(fake.Client(), _scope.Clock),
                Save = () => { saves++; return Task.CompletedTask; }
            };
            window.Open();
            Assert.Equal("Send 6 documents to DIAN", window.SendText);

            await window.SendCommand.ExecuteAsync(null);

            var documents = data.CoPayrollFilings!.Documents;
            Assert.Equal(["NE307", "NE308", "NE309", "NE310", "NE311", "NE312"], documents.Select(d => d.Number));
            Assert.All(documents, d => Assert.Equal(CoNominaStatus.Accepted, d.Status));
            Assert.Equal(313, data.Settings.Company.CoPayroll!.NextNominaNumber);
            Assert.Equal(2, saves);
            Assert.True(window.IsAllAccepted);
            Assert.False(window.CanSend);

            window.OpenAdjustment("NE309");
            window.AdjustReason = "Cédula mal digitada.";
            fake.On("POST /payroll-replacements", NominaAnswer("DIAN_ACEPTADO", "cune-na1"));
            await window.SendAdjustmentCommand.ExecuteAsync(null);

            Assert.Equal((CoNominaStatus.Replaced, CoNominaStatus.Accepted), (documents.Single(d => d.Number == "NE309").Status, documents.Single(d => d.Number == "NA1").Status));
            Assert.Equal(2, data.Settings.Company.CoPayroll.NextAdjustmentNumber);
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    [Fact]
    public void ADepositInTheCesantiasFund_IsReportedInThatMonthsDocument()
    {
        var data = Company();
        var january = Payroll(data);
        var month = new DateTime(2027, 2, 1);
        var february = CoPayrollService.Build(data, month, new DateTime(2027, 2, 26), data.Employees.ToDictionary(e => e.Id, _ => new CoPayInputs()), CoPayrollRates.Y2027);
        CoPayrollService.Approve(data, february, new DateTime(2027, 2, 26));
        data.CoPayrollFilings = new CoPayrollFilingRecords
        {
            Payments =
            [
                new PayrollPayment
                {
                    Id = "CES-2026", AgencyId = CoPayrollService.Cesantias, PeriodStart = new DateTime(2026, 1, 1), PeriodEnd = new DateTime(2026, 12, 31),
                    PaidOn = new DateTime(2027, 2, 10), Amount = 17_147_285m
                }
            ]
        };
        var line = february.Lines.Single(l => l.EmployeeId == Andres).Co!;
        var document = Document(Andres, "Andrés Felipe Cardona Ríos", line, "NE313", february.Id) with { Month = month };

        var accruals = CoNominaPayload.Build(data, document, production: true, SentAt)["accruals"]!.AsArray();

        // DIAN lets the employer report cesantías in the month they go into the fund (Oficio 900657 de 2022), so February carries 2026's 2,000,000.
        Assert.Equal(2_000_000m, Number(accruals.Single(a => Text(a!["code"]) == "CESANTIAS")!["amount"]));
        Assert.Equal(line.Earned + 2_000_000m, CoPayrollService.NominaEarned(data, Andres, month, line));
        Assert.Equal(line.Earned + 2_000_000m, accruals.Sum(a => Number(a!["amount"])));
        var inJanuary = january.Lines.Single(l => l.EmployeeId == Andres).Co!;
        Assert.Equal(inJanuary.Earned, CoPayrollService.NominaEarned(data, Andres, January, inJanuary));
    }

    [Fact]
    public async Task ANotaDeAjuste_AfterTheMonthIsRunAgain_CarriesTheNewRun()
    {
        var data = Company();
        var run = Payroll(data);
        var fake = new FakeDataico().On("POST /payroll-entries", NominaAnswer("DIAN_ACEPTADO"));
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            var window = new CoNominaModalViewModel
            {
                AsOf = new DateTime(2027, 2, 4), Sender = new CoNominaSender(fake.Client(), _scope.Clock), Save = () => Task.CompletedTask
            };
            window.Open();
            await window.SendCommand.ExecuteAsync(null);

            new PayrollService().Void(data, run);
            var inputs = data.Employees.ToDictionary(e => e.Id, e => new CoPayInputs { NightHours = e.Co!.UsualNightHours, OvertimeHours = e.Id == Andres ? 8m : 0m });
            var rerun = CoPayrollService.Build(data, January, PayDay, inputs, CoPayrollRates.Y2027);
            Assert.NotNull(CoPayrollService.Approve(data, rerun, PayDay));
            var now = rerun.Lines.Single(l => l.EmployeeId == Andres).Co!;

            window.Open();
            var row = window.Rows.Single(r => r.Employee == "Andrés Felipe Cardona Ríos");
            Assert.True(row.HasProblem);
            Assert.Equal("CC 1.036.654.221", row.IdNumber);
            window.OpenAdjustment(row.Number);
            Assert.Equal((true, true, EmployeesPageViewModel.CoMoney(now.Earned)), (window.AdjustFields[1].IsReadOnly, window.AdjustFields[2].IsReadOnly, window.AdjustFields[1].Now));

            fake.On("POST /payroll-replacements", NominaAnswer("DIAN_ACEPTADO", "cune-na1"));
            await window.SendAdjustmentCommand.ExecuteAsync(null);

            var adjustment = data.CoPayrollFilings!.Documents.Single(d => d.Number == "NA1");
            Assert.Equal((rerun.Id, now.Earned, now.Deductions, CoNominaStatus.Accepted), (adjustment.RunId, adjustment.Earned, adjustment.Deductions, adjustment.Status));
            Assert.Equal(now.Earned, CoNominaPayload.Build(data, adjustment, production: true, SentAt)["accruals"]!.AsArray().Sum(a => Number(a!["amount"])));
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    private static CoNominaDocument Document(string employeeId, string name, CoPayLine line, string number, string runId) => new()
    {
        Number = number, Kind = CoNominaKind.Individual, Month = January, EmployeeId = employeeId, EmployeeName = name,
        DocumentNumber = employeeId == Andres ? "1036654221" : "1000392718", Earned = line.Earned, Deductions = line.Deductions,
        Status = CoNominaStatus.Draft, IssuedAt = SentAt, RunId = runId
    };
}

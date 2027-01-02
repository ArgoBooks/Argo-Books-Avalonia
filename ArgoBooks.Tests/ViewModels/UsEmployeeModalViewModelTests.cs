using System.Globalization;
using System.Reflection;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsEmployeeModalViewModelTests : ModalViewModelTestBase
{
    private const string Directory = "https://www.acf.hhs.gov/css/contact-information/state-new-hire-reporting-websites";

    // A made-up certificate for the test edition's California, one field of each kind.
    private static readonly UsStateFormField[] CaliforniaForm =
    [
        new("filingStatus", "Filing status", UsStateFormFieldKind.Choice,
            [new UsStateFormOption("single", "Single"), new UsStateFormOption("married", "Married"), new UsStateFormOption("headOfHousehold", "Head of household")]),
        new("allowances", "Allowances", UsStateFormFieldKind.Count, Help: "Line 1"),
        new("deductions", "Deductions", UsStateFormFieldKind.Money),
        new("rate", "Rate", UsStateFormFieldKind.Percent),
        new("blind", "Blind", UsStateFormFieldKind.Toggle),
    ];

    private static readonly UsStateFormField[] HomeForm =
    [
        new("filingStatus", "Filing status", UsStateFormFieldKind.Choice,
            [new UsStateFormOption("single", "Single"), new UsStateFormOption("married", "Married")]),
    ];

    private static readonly UsStateFormField[] PhiladelphiaForm =
    [
        new("exempt", "Exempt from the wage tax", UsStateFormFieldKind.Toggle),
    ];

    private CensusHandler _census = new(null);

    /// <summary>The test edition (California, Ohio, Pennsylvania and Texas) with any further states given.</summary>
    private static UsPayrollRateTable Edition(params UsStateRates[] states)
    {
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        foreach (UsStateRates state in states)
        {
            edition.States[state.State] = [state];
        }

        return edition;
    }

    private UsEmployeeModalViewModel New(UsPayrollRateTable? edition = null, UsPayrollRateService? rates = null,
        IUsStateWithholdingSource? states = null, IErrorLogger? log = null)
    {
        rates ??= UsTestPayroll.Rates(edition ?? Edition());

        // The app reads the tables at launch, so the window under test opens on tables already read.
        rates.GetAll();
        return new UsEmployeeModalViewModel(
            new EditionLocalAreas(rates, UsTestPayroll.AreasDate),
            rates,
            UsTestPayroll.AreasDate,
            states ?? new FakeStates(new FormState("CA", CaliforniaForm), new FormState("NJ", HomeForm), new FormState("NY", HomeForm)),
            new FakeLocals(new FormLocal("PA", PhiladelphiaForm)),
            new UsCensusGeocoder(_census),
            log);
    }

    private UsEmployeeModalViewModel Opened(UsPayrollRateTable? edition = null, CensusHandler? census = null,
        IUsStateWithholdingSource? states = null, IErrorLogger? log = null)
    {
        _census = census ?? _census;
        var vm = New(edition, states: states, log: log);
        vm.OpenAdd();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        return vm;
    }

    private static void Work(UsEmployeeModalViewModel vm, string state, string zip)
    {
        vm.WorkState = state;
        vm.WorkZip = zip;
    }

    private static UsFormFieldRow Field(UsStateFormSection? section, string key) =>
        Assert.Single(Assert.IsType<UsStateFormSection>(section).Fields, f => f.Key == key);

    private static List<string> Ticked(IEnumerable<UsLocalAreaChoice> choices) =>
        choices.Where(c => c.IsSelected).Select(c => c.Area.Id).ToList();

    #region Opening

    [Fact]
    public async Task TheWindowOpensAtOnceAndFillsInOnceTheTablesAreRead()
    {
        using var gate = new ManualResetEventSlim(false);
        int testThread = Environment.CurrentManagedThreadId;
        int readOn = testThread;
        bool read = false;
        var embedded = UsRateTestData.Embedded(Edition());
        var rates = new UsPayrollRateService(
            new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-us-none-" + Guid.NewGuid().ToString("N"))),
            () =>
            {
                readOn = Environment.CurrentManagedThreadId;
                gate.Wait(TimeSpan.FromSeconds(10));
                read = true;
                return embedded();
            });
        var employee = new Employee
        {
            Id = "EMP-001",
            Name = "Dana Smith",
            PayRate = 52000m,
            Us = new UsEmployee { WorkAddress = new Address { State = "PA", ZipCode = "19103" }, WorkLocalAreaIds = ["PA-510101"] },
        };
        Company.Employees.Add(employee);
        var vm = new UsEmployeeModalViewModel(new EditionLocalAreas(rates, UsTestPayroll.AreasDate), rates, UsTestPayroll.AreasDate,
            new FakeStates(), new FakeLocals(), new UsCensusGeocoder(_census));

        // The window's first binding pass reads its notes as it opens, which must not wait on the read.
        bool readBeforeTheNotes = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsOpen))
            {
                _ = (vm.NewHireNote, vm.NewHireLink, vm.ShowHomeCertificate, vm.HomeCertificateText);
                readBeforeTheNotes = read;
            }
        };

        vm.OpenEdit(employee);

        Assert.False(readBeforeTheNotes);
        Assert.True(vm.IsOpen);
        Assert.True(vm.IsLoadingRates);
        Assert.Empty(vm.WorkAreaChoices);
        vm.SaveCommand.Execute(null);
        Assert.True(vm.IsOpen);

        gate.Set();
        await vm.RatesLoaded;

        Assert.NotEqual(testThread, readOn);
        Assert.False(vm.IsLoadingRates);
        Assert.Equal("Dana Smith", vm.Name);
        Assert.Equal(["PA-510101"], Ticked(vm.WorkAreaChoices));
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public async Task AFaultFillingInTheWindowAfterTheReadIsLogged()
    {
        var log = new RecordingErrorLogger();
        UsPayrollRateService rates = UsTestPayroll.Rates(Edition());
        (UsEmployeeModalViewModel vm, Employee employee) = BrokenWindow(rates, log);
        Address workAddress = employee.Us!.WorkAddress;

        ConfirmationDialogViewModel dialog = await WithDialog(async () =>
        {
            vm.OpenEdit(employee);
            await vm.RatesLoaded;
            vm.SaveCommand.Execute(null);
        });

        Assert.Contains(log.Errors, e => e.Context == "Payroll.FillUsEmployee" && e.Exception is InvalidOperationException);
        Assert.False(vm.IsOpen);
        Assert.Equal("Couldn't open this employee", dialog.Title);
        Assert.Same(workAddress, employee.Us.WorkAddress);
    }

    [Fact]
    public async Task AFaultFillingInTheWindowOnReadTablesIsLoggedTheSameWay()
    {
        var log = new RecordingErrorLogger();
        UsPayrollRateService rates = UsTestPayroll.Rates(Edition());
        rates.GetAll();
        (UsEmployeeModalViewModel vm, Employee employee) = BrokenWindow(rates, log);

        ConfirmationDialogViewModel dialog = await WithDialog(() =>
        {
            vm.OpenEdit(employee);
            return Task.CompletedTask;
        });

        Assert.Contains(log.Errors, e => e.Context == "Payroll.FillUsEmployee" && e.Exception is InvalidOperationException);
        Assert.False(vm.IsOpen);
        Assert.Equal("Couldn't open this employee", dialog.Title);
    }

    /// <summary>A California employee and a window whose state classes fail to load, so it can't fill in their forms.</summary>
    private (UsEmployeeModalViewModel Window, Employee Employee) BrokenWindow(UsPayrollRateService rates, IErrorLogger log)
    {
        var employee = new Employee
        {
            Id = "EMP-001",
            Name = "Dana Smith",
            PayRate = 52000m,
            Us = new UsEmployee { WorkAddress = new Address { State = "CA", ZipCode = "94105" } },
        };
        Company.Employees.Add(employee);
        var vm = new UsEmployeeModalViewModel(new EditionLocalAreas(rates, UsTestPayroll.AreasDate), rates, UsTestPayroll.AreasDate,
            new BrokenStates(), new FakeLocals(), new UsCensusGeocoder(_census), log);
        return (vm, employee);
    }

    private static readonly PropertyInfo DialogProperty = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    /// <summary>Runs the work with a dialog the app shows its notices in, and returns it.</summary>
    private static async Task<ConfirmationDialogViewModel> WithDialog(Func<Task> work)
    {
        var dialog = new ConfirmationDialogViewModel();
        object? prior = DialogProperty.GetValue(null);
        DialogProperty.SetValue(null, dialog);
        try
        {
            await work();
            return dialog;
        }
        finally
        {
            dialog.Close();
            DialogProperty.SetValue(null, prior);
        }
    }

    #endregion

    #region Local areas

    [Fact]
    public void ZipWithOneAreaSelectsIt()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");

        var choice = Assert.Single(vm.WorkAreaChoices);
        Assert.True(choice.IsSelected);

        // The test area's 0.0375 resident and 0.0344 non-resident rates, as percents.
        Assert.Equal("Philadelphia (3.75% resident, 3.44% non-resident)", choice.Text);
        Assert.Equal(choice.Text, vm.WorkSingleAreaText);
        Assert.True(vm.ShowWorkAreas);
        Assert.False(vm.ShowWorkAreaList);
    }

    [Fact]
    public void ALoneAreaThatHoldsOnlyPartOfTheZipIsListedUnticked()
    {
        UsPayrollRateTable edition = Edition();
        edition.ZipMajority.Remove("19103");
        var vm = Opened(edition);
        Work(vm, "PA", "19103");

        UsLocalAreaChoice choice = Assert.Single(vm.WorkAreaChoices);
        Assert.Equal("PA-510101", choice.Area.Id);
        Assert.False(choice.IsSelected);
        Assert.True(vm.ShowWorkAreaList);
        Assert.Equal("This tax area covers only part of this ZIP code. Tick it if the address is inside it, or find it from the address.", vm.WorkAreasNote);
    }

    [Fact]
    public void ZipWithSeveralAreasListsThemUnselectedWithTheirRates()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");

        Assert.Equal(3, vm.WorkAreaChoices.Count);
        Assert.All(vm.WorkAreaChoices, c => Assert.False(c.IsSelected));
        Assert.Equal("This ZIP code covers more than one tax area. Pick theirs, or find it from the address.", vm.WorkAreasNote);
        Assert.True(vm.ShowWorkAreaList);

        // 0.025 both ways, 0.02 both ways, and 0.0075 resident with 0 non-resident.
        Assert.Equal(
            ["Columbus (2.5%)", "Dublin (2%)", "Dublin City SD (0.75% resident, 0% non-resident)"],
            vm.WorkAreaChoices.Select(c => c.Text).ToList());
    }

    [Fact]
    public void ZipWithNoLocalTaxShowsNone()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");

        Assert.Empty(vm.WorkAreaChoices);
        Assert.False(vm.ShowWorkAreas);
    }

    [Fact]
    public void ChangingWorkStateClearsWorkAreas()
    {
        var vm = Opened();
        Work(vm, "OH", "43215");
        vm.WorkAreaChoices.Single(c => c.Area.Name == "Columbus").IsSelected = true;

        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);

        Assert.Equal(["PA-510101"], Company.Employees.Single().Us!.WorkLocalAreaIds);
    }

    [Fact]
    public void SaveWritesUsDetailsAndWorkState()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;
        vm.HomeState = "PA";
        vm.HomeZip = "19103";
        vm.Ssn = "123-45-6789";

        vm.SaveCommand.Execute(null);

        Employee saved = Assert.Single(Company.Employees);
        Assert.Equal("OH", saved.Province);
        Assert.Equal(["OH-22694"], saved.Us!.WorkLocalAreaIds);
        Assert.Equal(["PA-510101"], saved.Us.HomeLocalAreaIds);
        Assert.Equal("123456789", saved.Us.Ssn);
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void EditingKeepsTheTabsThisFormDoesNotOwn()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.Us!.EmployerHsaPerPeriod = 25m;

        vm.OpenEdit(saved);
        vm.Name = "Dana Jones";
        vm.SaveCommand.Execute(null);
        Assert.Equal(25m, saved.Us.EmployerHsaPerPeriod);
        Assert.Equal(["PA-510101"], saved.Us.WorkLocalAreaIds);

        Undo();
        Assert.Equal("Dana Smith", saved.Name);
        Assert.Equal(25m, saved.Us!.EmployerHsaPerPeriod);
    }

    [Fact]
    public void EditingWithNoTablesKeepsTheSavedAreasWithoutCallingThemChanged()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.HomeState = "PA";
        vm.HomeZip = "19104";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        var bare = New(rates: UsTestPayroll.Rates(Array.Empty<UsPayrollRateTable>()));
        bare.OpenEdit(saved);
        Assert.Empty(bare.WorkAreaChoices);
        Assert.Empty(bare.HomeAreaChoices);
        bare.Name = "Dana Jones";
        bare.SaveCommand.Execute(null);

        Assert.Equal(["PA-510101"], saved.Us!.WorkLocalAreaIds);
        Assert.Equal(["PA-510101"], saved.Us.HomeLocalAreaIds);
    }

    /// <summary>The test edition with Philadelphia retired and a new Philadelphia area in its place.</summary>
    private static UsPayrollRateTable PhiladelphiaRenumbered()
    {
        UsPayrollRateTable edition = Edition();
        edition.Area("PA-510101")!.Retired = true;
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-510102", State = "PA", Name = "Philadelphia", ResidentRate = 0.0374m, NonresidentRate = 0.0343m, CollectorId = "PA-PHILA",
        });
        edition.Zips["19103"] = ["PA-510101", "PA-510102"];
        return edition;
    }

    [Fact]
    public void ARetiredAreaStaysSavedUntilTheOwnerPicksItsReplacement()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        var changed = New(PhiladelphiaRenumbered());
        changed.OpenEdit(saved);

        UsLocalAreaChoice old = Assert.Single(changed.WorkAreaChoices, c => c.IsChanged);
        Assert.Equal("PA-510101", old.Area.Id);
        Assert.True(old.IsSelected);
        Assert.Equal("This tax area ended or changed. Pick their local tax again.", old.ChangedNote);
        UsLocalAreaChoice replacement = Assert.Single(changed.WorkAreaChoices, c => !c.IsChanged);
        Assert.Equal("PA-510102", replacement.Area.Id);
        Assert.False(replacement.IsSelected);
        Assert.Equal(string.Empty, replacement.ChangedNote);
        Assert.True(changed.ShowWorkAreaList);

        changed.Name = "Dana Jones";
        changed.SaveCommand.Execute(null);
        Assert.Equal(["PA-510101"], saved.Us!.WorkLocalAreaIds);

        changed.OpenEdit(saved);
        changed.WorkAreaChoices.Single(c => !c.IsChanged).IsSelected = true;
        Assert.False(changed.WorkAreaChoices.Single(c => c.IsChanged).IsSelected);
        changed.SaveCommand.Execute(null);
        Assert.Equal(["PA-510102"], saved.Us.WorkLocalAreaIds);
    }

    [Fact]
    public void AChangedAreaStaysInViewWhenTheNewZipHasNoLocalTax()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        var changed = New(PhiladelphiaRenumbered());
        changed.OpenEdit(saved);
        Work(changed, "TX", "75201");

        UsLocalAreaChoice old = Assert.Single(changed.WorkAreaChoices);
        Assert.True(old.IsChanged);
        Assert.True(old.IsSelected);
        Assert.Equal("This tax area ended or changed. Pick their local tax again.", old.ChangedNote);
        Assert.True(changed.ShowWorkAreas);
        Assert.True(changed.ShowWorkAreaList);

        changed.SaveCommand.Execute(null);
        Assert.Equal(["PA-510101"], saved.Us!.WorkLocalAreaIds);
    }

    [Fact]
    public void UntickingOneBoxKeepsTheOtherChangedAreas()
    {
        var vm = Opened();
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.Us!.WorkLocalAreaIds = ["OH-22694", "OH-OLD-1", "OH-OLD-2"];

        vm.OpenEdit(saved);
        Assert.Equal(["OH-OLD-1", "OH-OLD-2"], vm.WorkAreaChoices.Where(c => c.IsChanged).Select(c => c.Text).ToList());
        Assert.Equal(["OH-OLD-1", "OH-OLD-2", "OH-22694"], Ticked(vm.WorkAreaChoices));

        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = false;
        Assert.Equal(["OH-OLD-1", "OH-OLD-2"], Ticked(vm.WorkAreaChoices));

        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-OLD-1").IsSelected = false;
        Assert.Equal(["OH-OLD-2"], Ticked(vm.WorkAreaChoices));

        vm.SaveCommand.Execute(null);
        Assert.Equal(["OH-OLD-2"], saved.Us.WorkLocalAreaIds);
    }

    /// <summary>Both half-years over the test areas, with a made-up Riverdale LSD in July 2026's edition only and a made-up Columbus area for its ZIP in January 2027's.</summary>
    private static UsPayrollRateService RiverdaleEndsWithTheYear()
    {
        UsPayrollRateTable july = UsTestPayroll.Edition("2026-07");
        july.LocalAreas.Add(new UsLocalAreaRates { Id = "OH-3305", State = "OH", Name = "Riverdale LSD", ResidentRate = 0.01m, CollectorId = "OH-SD" });
        july.Zips["43215"].Add("OH-3305");

        UsPayrollRateTable january = UsTestPayroll.Edition("2027-01");
        january.LocalAreas.Add(new UsLocalAreaRates { Id = "OH-9500", State = "OH", Name = "Columbus JEDD", ResidentRate = 0.025m, CollectorId = "OH-COLUMBUS" });
        january.Zips["43215"].Add("OH-9500");
        return UsTestPayroll.Rates(july, january);
    }

    private UsEmployeeModalViewModel OnDate(UsPayrollRateService rates, DateTime today)
    {
        rates.GetAll();
        return new(null, rates, today, new FakeStates(new FormState("CA", CaliforniaForm)), new FakeLocals(), new UsCensusGeocoder(_census));
    }

    private Employee RiverdaleEmployee(UsPayrollRateService rates)
    {
        var vm = OnDate(rates, new DateTime(2026, 12, 1));
        vm.OpenAdd();
        vm.Name = "Jane Doe";
        vm.PayRate = "52000";
        Work(vm, "OH", "43215");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-3305").IsSelected = true;
        vm.SaveCommand.Execute(null);
        return Company.Employees.Single();
    }

    private void Paid(Employee employee, DateTime payDate, PayRunStatus status = PayRunStatus.Approved) =>
        Company.PayRuns.Add(new PayRun
        {
            Id = "PR-" + Company.PayRuns.Count, PayDate = payDate, Status = status, Lines = [new PayRunLine { EmployeeId = employee.Id }],
        });

    [Fact]
    public void TheWindowReadsTheEditionForTheEmployeesNextPayDate()
    {
        UsPayrollRateService rates = RiverdaleEndsWithTheYear();
        Employee saved = RiverdaleEmployee(rates);
        Paid(saved, new DateTime(2026, 12, 19));

        // Paid every two weeks, so on 30 December their next pay is 2 January, in the edition without Riverdale.
        var vm = OnDate(rates, new DateTime(2026, 12, 30));
        vm.OpenEdit(saved);

        UsLocalAreaChoice old = Assert.Single(vm.WorkAreaChoices, c => c.IsChanged);
        Assert.Equal("OH-3305", old.Area.Id);
        Assert.Equal("Riverdale LSD", old.Text);
        Assert.True(old.IsSelected);
        Assert.Equal("This tax area ended or changed. Pick their local tax again.", old.ChangedNote);
        Assert.Contains(vm.WorkAreaChoices, c => c.Area.Id == "OH-9500" && !c.IsChanged);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(PayRunStatus.Void)]
    public void WithNoApprovedPayTheWindowReadsTodaysEdition(PayRunStatus? status)
    {
        UsPayrollRateService rates = RiverdaleEndsWithTheYear();
        Employee saved = RiverdaleEmployee(rates);
        if (status is { } voided)
        {
            Paid(saved, new DateTime(2026, 12, 19), voided);
        }

        var vm = OnDate(rates, new DateTime(2026, 12, 30));
        vm.OpenEdit(saved);

        Assert.DoesNotContain(vm.WorkAreaChoices, c => c.IsChanged);
        Assert.Contains(vm.WorkAreaChoices, c => c.Area.Id == "OH-3305" && c.IsSelected);
        Assert.DoesNotContain(vm.WorkAreaChoices, c => c.Area.Id == "OH-9500");
    }

    [Fact]
    public void AnAreaNoLoadedEditionKnowsShowsItsId()
    {
        var vm = Opened();
        Work(vm, "OH", "43215");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.Us!.WorkLocalAreaIds = ["OH-NEVER"];

        vm.OpenEdit(saved);

        UsLocalAreaChoice old = Assert.Single(vm.WorkAreaChoices, c => c.IsChanged);
        Assert.Equal("OH-NEVER", old.Text);
    }

    #endregion

    #region Full list

    /// <summary>The test edition with a made-up Ohio JEDD no ZIP code or Census key reaches, a retired area, and an area the state's rules apply without a pick.</summary>
    private static UsPayrollRateTable WithJedd()
    {
        UsPayrollRateTable edition = Edition();
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "OH-9001", State = "OH", Name = "Akron-Bath-Copley JEDD", Kind = "jedd", ResidentRate = 0.0225m, NonresidentRate = 0.0225m,
            CollectorId = "OH-RITA",
        });
        edition.LocalAreas.Add(new UsLocalAreaRates { Id = "OH-0100", State = "OH", Name = "Ada", ResidentRate = 0.01m, Retired = true });
        edition.LocalAreas.Add(new UsLocalAreaRates { Id = "OH-STATE", State = "OH", Name = "Anywhere", Kind = "statewide", ResidentRate = 0.01m });
        return edition;
    }

    [Fact]
    public void TheFullListOffersNothingUntilTwoLettersAreTyped()
    {
        var vm = Opened(WithJedd());
        Work(vm, "OH", "43215");
        Assert.True(vm.HasWorkStateAreas);
        Assert.Empty(vm.WorkStateAreas);

        vm.WorkStateAreaSearch = "A";
        Assert.Empty(vm.WorkStateAreas);

        vm.WorkStateAreaSearch = "Akron";
        Assert.Equal("Akron-Bath-Copley JEDD (2.25%)", vm.WorkStateAreas[0].Text);

        vm.WorkStateAreaSearch = "Ada";
        Assert.DoesNotContain(vm.WorkStateAreas, a => a.Area.Id == "OH-0100");
        vm.WorkStateAreaSearch = "Anywhere";
        Assert.DoesNotContain(vm.WorkStateAreas, a => a.Area.Id == "OH-STATE");

        Work(vm, "TX", "75201");
        Assert.Empty(vm.WorkStateAreas);
        Assert.False(vm.HasWorkStateAreas);
    }

    [Fact]
    public void TheFullListOffersOnlyTheFiftyBestMatches()
    {
        UsPayrollRateTable edition = Edition();
        for (int i = 1; i <= 120; i++)
        {
            edition.LocalAreas.Add(new UsLocalAreaRates { Id = $"PA-{900000 + i}", State = "PA", Name = $"Brook Township {i}", Kind = "eit", ResidentRate = 0.01m });
        }

        var vm = Opened(edition);
        Work(vm, "PA", "19103");
        vm.WorkStateAreaSearch = "Brook";

        Assert.Equal(50, vm.WorkStateAreas.Count);
        Assert.All(vm.WorkStateAreas, a => Assert.StartsWith("Brook Township", a.Text));
    }

    [Fact]
    public void AnAreaPickedFromTheFullListIsTickedBesideTheZipsAndSaved()
    {
        var vm = Opened(WithJedd());
        Work(vm, "OH", "43215");
        Assert.Equal(["OH-18000"], Ticked(vm.WorkAreaChoices));

        vm.WorkStateAreaSearch = "Akron";
        vm.SelectedWorkStateArea = vm.WorkStateAreas.Single(a => a.Area.Id == "OH-9001");

        Assert.Equal(["OH-18000", "OH-9001"], Ticked(vm.WorkAreaChoices));
        Assert.True(vm.ShowWorkAreaList);
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        Assert.Equal(["OH-18000", "OH-9001"], saved.Us!.WorkLocalAreaIds);

        vm.OpenEdit(saved);
        Assert.Equal(["OH-18000", "OH-9001"], Ticked(vm.WorkAreaChoices));
    }

    [Fact]
    public void APennsylvaniaAreaPickedFromTheFullListBringsItsLocalServicesTax()
    {
        UsPayrollRateTable edition = Edition();
        edition.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-190501", State = "PA", Name = "Bloomsburg Town", Kind = "eit", ResidentRate = 0.01m, NonresidentRate = 0.01m });
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-190501-LST", State = "PA", Name = "Bloomsburg Town local services tax", Kind = "lst", Family = "pa-lst", FlatAmount = 52m, FlatPer = "year",
        });
        var vm = Opened(edition);
        Work(vm, "PA", "19103");

        vm.WorkStateAreaSearch = "Bloomsburg";
        vm.SelectedWorkStateArea = vm.WorkStateAreas.Single(a => a.Area.Id == "PA-190501");

        Assert.Equal(["PA-510101", "PA-190501", "PA-190501-LST"], Ticked(vm.WorkAreaChoices));
    }

    [Fact]
    public void AnOhioCityPickedFromTheFullListReplacesTheCityTheZipFound()
    {
        UsPayrollRateTable edition = WithJedd();
        edition.Area("OH-18000")!.Family = "oh-municipal";
        edition.Area("OH-9001")!.Family = "oh-municipal";
        var vm = Opened(edition);
        Work(vm, "OH", "43215");

        vm.WorkStateAreaSearch = "Akron";
        vm.SelectedWorkStateArea = vm.WorkStateAreas.Single(a => a.Area.Id == "OH-9001");

        Assert.Equal(["OH-9001"], Ticked(vm.WorkAreaChoices));
    }

    [Fact]
    public void APennsylvaniaAreaPickedFromTheFullListReplacesTheEarnedIncomeTaxAreaTheZipFound()
    {
        UsPayrollRateTable edition = Edition();
        edition.Area("PA-510101")!.Family = "pa-philadelphia";
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-190501", State = "PA", Name = "Bloomsburg Town", Kind = "eit", Family = "pa-eit", ResidentRate = 0.01m, NonresidentRate = 0.01m,
        });
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "PA-190501-LST", State = "PA", Name = "Bloomsburg Town local services tax", Kind = "lst", Family = "pa-lst", FlatAmount = 52m, FlatPer = "year",
        });
        var vm = Opened(edition);
        Work(vm, "PA", "19103");

        vm.WorkStateAreaSearch = "Bloomsburg";
        vm.SelectedWorkStateArea = vm.WorkStateAreas.Single(a => a.Area.Id == "PA-190501");

        Assert.Equal(["PA-190501", "PA-190501-LST"], Ticked(vm.WorkAreaChoices));
    }

    [Fact]
    public void PickingFromTheFullListReplacesAChangedArea()
    {
        var vm = Opened(WithJedd());
        Work(vm, "OH", "43215");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.Us!.WorkLocalAreaIds = ["OH-GONE"];
        vm.OpenEdit(saved);

        vm.WorkStateAreaSearch = "Akron";
        vm.SelectedWorkStateArea = vm.WorkStateAreas.Single(a => a.Area.Id == "OH-9001");

        Assert.Equal(["OH-9001"], Ticked(vm.WorkAreaChoices));
        Assert.Contains(vm.WorkAreaChoices, c => c.IsChanged && !c.IsSelected);
        vm.SaveCommand.Execute(null);
        Assert.Equal(["OH-9001"], saved.Us.WorkLocalAreaIds);
    }

    [Fact]
    public void TheHomeSideHasItsOwnFullList()
    {
        var vm = Opened(WithJedd());
        Work(vm, "OH", "43215");
        vm.HomeState = "PA";
        vm.HomeStateAreaSearch = "Phil";

        UsLocalAreaOption philadelphia = Assert.Single(vm.HomeStateAreas);
        vm.SelectedHomeStateArea = philadelphia;

        Assert.Equal(["PA-510101"], Ticked(vm.HomeAreaChoices));
        Assert.Equal(["OH-18000"], Ticked(vm.WorkAreaChoices));

        vm.HomeCountry = "Canada";
        Assert.Empty(vm.HomeStateAreas);
        Assert.False(vm.HasHomeStateAreas);
    }

    #endregion

    #region Find from address

    /// <summary>The test edition, with the recorded Dublin City School District GEOID mapped to its made-up Dublin City SD area.</summary>
    private static UsPayrollRateTable DublinMapped()
    {
        UsPayrollRateTable edition = Edition();
        edition.Census["unsd:3904702"] = ["OH-SD-2502"];
        return edition;
    }

    [Fact]
    public async Task FindFromAddressPicksTheAreasTheCensusBureauPlacesTheAddressIn()
    {
        var census = new CensusHandler(CensusResponses.SawmillRoad);
        var vm = Opened(DublinMapped(), census);
        vm.WorkStreet = "6000 Sawmill Rd";
        vm.WorkCity = "Dublin";
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;
        Assert.Empty(census.Requests);

        await vm.FindWorkAreaFromAddressCommand.ExecuteAsync(null);

        Uri sent = Assert.Single(census.Requests);
        Assert.Contains("street=6000%20Sawmill%20Rd&city=Dublin&state=OH&zip=43017", sent.Query);

        // The recorded match is Columbus city (place 3918000) and the Dublin City School District (unsd 3904702), not Dublin city.
        Assert.Equal(["OH-18000", "OH-SD-2502"], Ticked(vm.WorkAreaChoices));
        Assert.Equal(string.Empty, vm.WorkAreasNote);

        vm.SaveCommand.Execute(null);
        Assert.Equal(["OH-18000", "OH-SD-2502"], Company.Employees.Single().Us!.WorkLocalAreaIds);
    }

    [Fact]
    public async Task FindFromAddressAddsAnAreaTheZipListLacks()
    {
        var census = new CensusHandler(CensusResponses.SawmillRoad);
        var vm = Opened(DublinMapped(), census);
        Work(vm, "OH", "43017");
        vm.HomeStreet = "6000 Sawmill Rd";
        vm.HomeCity = "Columbus";
        vm.HomeState = "OH";
        vm.HomeZip = "43215";
        Assert.Equal(["OH-18000"], Ticked(vm.HomeAreaChoices));

        await vm.FindHomeAreaFromAddressCommand.ExecuteAsync(null);

        Assert.Equal(["OH-18000", "OH-SD-2502"], Ticked(vm.HomeAreaChoices));
        Assert.True(vm.ShowHomeAreaList);
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        Assert.Equal(["OH-18000", "OH-SD-2502"], saved.Us!.HomeLocalAreaIds);

        vm.OpenEdit(saved);
        Assert.Equal(["OH-18000", "OH-SD-2502"], Ticked(vm.HomeAreaChoices));
        Assert.DoesNotContain(vm.HomeAreaChoices, c => c.IsChanged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FindFromAddressWithNoMatchOrNoNetworkLeavesTheList(bool offline)
    {
        var vm = Opened(DublinMapped(), new CensusHandler(offline ? null : CensusResponses.NoMatch));
        vm.WorkStreet = "99999 Nowhere Lane";
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;

        await vm.FindWorkAreaFromAddressCommand.ExecuteAsync(null);

        Assert.Equal(["OH-22694"], Ticked(vm.WorkAreaChoices));
        Assert.Equal(3, vm.WorkAreaChoices.Count);
        Assert.Equal("The Census Bureau couldn't match this address. Pick the area from the list.", vm.WorkAreasNote);
    }

    [Fact]
    public async Task FindFromAddressInNoKnownAreaLeavesTheList()
    {
        UsPayrollRateTable edition = Edition();
        edition.Census.Clear();
        var vm = Opened(edition, new CensusHandler(CensusResponses.SawmillRoad));
        vm.WorkStreet = "6000 Sawmill Rd";
        Work(vm, "OH", "43017");
        vm.WorkAreaChoices.Single(c => c.Area.Id == "OH-22694").IsSelected = true;

        await vm.FindWorkAreaFromAddressCommand.ExecuteAsync(null);

        Assert.Equal(["OH-22694"], Ticked(vm.WorkAreaChoices));
        Assert.Equal("No local tax area covers this address. Check the list.", vm.WorkAreasNote);
    }

    [Fact]
    public void OnlyTheButtonSendsAnAddressToTheCensusBureau()
    {
        var census = new CensusHandler(CensusResponses.SawmillRoad);
        var vm = Opened(DublinMapped(), census);
        vm.WorkStreet = "6000 Sawmill Rd";
        vm.WorkCity = "Dublin";
        Work(vm, "OH", "43017");
        vm.HomeStreet = "6000 Sawmill Rd";
        vm.HomeState = "OH";
        vm.HomeZip = "43017";
        vm.WorkAreaChoices[0].IsSelected = true;
        vm.SaveCommand.Execute(null);
        vm.OpenEdit(Company.Employees.Single());

        Assert.Empty(census.Requests);
    }

    #endregion

    #region New hire and certificate notes

    [Fact]
    public void NewHireNoteUsesTheWorkStatesPageAndDays()
    {
        // California's DE 44 (2026), page 2: report new hires to the New Employee Registry within 20 calendar days.
        UsStateRates california = UsEngineTestData.State("CA");
        california.NewHire = new UsNewHire { Url = "https://edd.ca.gov/en/payroll_taxes/new_hire_reporting", Days = 20 };

        // A made-up 7 days and no page, to show both come from the state's file.
        UsStateRates ohio = UsEngineTestData.State("OH");
        ohio.NewHire = new UsNewHire { Url = string.Empty, Days = 7 };

        var vm = Opened(Edition(california, ohio));
        Work(vm, "CA", string.Empty);
        Assert.True(vm.ShowNewHireNote);
        Assert.Equal("Report new hires to California within 20 days.", vm.NewHireNote);
        Assert.Equal("https://edd.ca.gov/en/payroll_taxes/new_hire_reporting", vm.NewHireLink);

        vm.WorkState = "OH";
        Assert.Equal("Report new hires to Ohio within 7 days.", vm.NewHireNote);
        Assert.Equal(Directory, vm.NewHireLink);

        vm.WorkState = "NV";
        Assert.Equal("Report new hires to Nevada within 20 days.", vm.NewHireNote);
        Assert.Equal(Directory, vm.NewHireLink);
    }

    [Fact]
    public void CertificateTickNamesTheWorkStatesCertificate()
    {
        // REV-415, page 10: Pennsylvania and New Jersey have a reciprocal agreement.
        UsStateRates newJersey = UsEngineTestData.State("NJ");
        newJersey.Reciprocity = ["PA"];
        var vm = Opened(Edition(newJersey));
        Work(vm, "PA", "19103");
        vm.HomeState = "PA";
        Assert.False(vm.ShowHomeCertificate);

        // REV-415, page 10: a New Jersey resident files the REV-419 with the Pennsylvania employer.
        vm.HomeState = "NJ";
        Assert.True(vm.ShowHomeCertificate);
        Assert.Equal("They gave you Pennsylvania's exemption certificate", vm.HomeCertificateText);
    }

    [Fact]
    public void TheCertificateBoxShowsOnlyForAStatePairTheHomeStatesReciprocityLists()
    {
        UsStateRates newJersey = UsEngineTestData.State("NJ");
        newJersey.Reciprocity = ["PA"];
        var vm = Opened(Edition(newJersey, UsEngineTestData.State("NY")));
        Work(vm, "PA", "19103");
        vm.HomeState = "NJ";
        Assert.True(vm.ShowHomeCertificate);

        // New Jersey has no agreement with New York, so a New Jersey resident working there has no certificate to give.
        Work(vm, "NY", "10001");
        Assert.False(vm.ShowHomeCertificate);

        vm.HomeStateCertificateFiled = true;
        Assert.Null(vm.HomeStateForm);
        vm.SaveCommand.Execute(null);
        Assert.False(Company.Employees.Single().Us!.HomeStateCertificateFiled);
    }

    [Fact]
    public void ADistrictD4DomicileAnswerCountsAsTheVirginiaResidentsCertificate()
    {
        // Virginia's employer withholding instructions: DC residents are exempt under reciprocity, and Virginia lists DC.
        UsStateRates virginia = UsEngineTestData.State("VA");
        virginia.Reciprocity = ["DC", "KY", "MD", "PA", "WV"];
        var states = new FakeStates(new DcWithholding(), new FormState("VA", HomeForm));
        UsStateRates district = UsTestEditions.Load("2026-07").StateFor("DC", UsTestPayroll.AreasDate)!;
        var vm = Opened(Edition(district, virginia), states: states);
        Work(vm, "DC", "20001");
        vm.HomeState = "VA";
        Assert.True(vm.ShowHomeCertificate);
        Assert.Null(vm.HomeStateForm);

        // D-4 line 5: a domicile outside DC is the same claim as handing over the certificate.
        Field(vm.WorkStateForm, "domicileElsewhere").IsOn = true;

        UsStateFormSection home = Assert.IsType<UsStateFormSection>(vm.HomeStateForm);
        Assert.Equal("VA", home.State);
        Assert.Equal("Virginia withholds for them instead of District of Columbia.", home.Note);

        Field(vm.WorkStateForm, "domicileElsewhere").IsOn = false;
        Assert.Null(vm.HomeStateForm);
    }

    #endregion

    #region Tips

    private static TippedJobOption Job(UsEmployeeModalViewModel vm, string code) => vm.TippedJobs.Single(j => j.Code == code);

    [Fact]
    public void GetsTipsSavesTheOccupationCode()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.GetsTips = true;
        vm.SelectedTippedJob = vm.TippedJobs.Single(j => j.Name == "Bartenders");
        vm.SaveCommand.Execute(null);

        Employee saved = Assert.Single(Company.Employees);
        Assert.True(saved.Us!.GetsTips);
        Assert.Equal("101", saved.Us.TippedOccupationCode);

        vm.OpenEdit(saved);
        Assert.True(vm.GetsTips);
        Assert.Equal("101", vm.SelectedTippedJob?.Code);
    }

    [Fact]
    public void NotListedSavesZeroCodes()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.GetsTips = true;
        vm.SelectedTippedJob = vm.TippedJobs[0];
        vm.SaveCommand.Execute(null);

        Assert.Equal(72, vm.TippedJobs.Count);
        Assert.Equal("000", Company.Employees.Single().Us!.TippedOccupationCode);
    }

    [Fact]
    public void TippedJobIsRequiredWhenTicked()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.GetsTips = true;
        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.True(vm.IsOpen);
        Assert.Equal("Choose the tipped job for this employee.", vm.TippedJobError);
        Assert.Equal(1, vm.SelectedTabIndex);
    }

    [Fact]
    public void UntickingKeepsTheCode()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.GetsTips = true;
        vm.SelectedTippedJob = Job(vm, "102");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        vm.OpenEdit(saved);
        vm.GetsTips = false;
        Assert.True(vm.HasChanges);
        vm.SaveCommand.Execute(null);

        Assert.False(saved.Us!.GetsTips);
        Assert.Equal("102", saved.Us.TippedOccupationCode);
        vm.OpenEdit(saved);
        Assert.Equal("102", vm.SelectedTippedJob?.Code);
    }

    [Fact]
    public void TipsChangeMarksTheWindowDirty()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.GetsTips = true;
        vm.SelectedTippedJob = Job(vm, "101");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        vm.OpenEdit(saved);
        Assert.False(vm.HasChanges);
        vm.SelectedTippedJob = Job(vm, "102");
        Assert.True(vm.HasChanges);
        vm.SelectedTippedJob = Job(vm, "101");
        vm.GetsTips = false;
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public void TickingAndUntickingTipsLeavesTheWindowClean()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.SaveCommand.Execute(null);

        vm.OpenEdit(Company.Employees.Single());
        vm.GetsTips = true;
        vm.GetsTips = false;

        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void EarlierTipBoxesShowWhenGetsTipsOrSavedTips()
    {
        var vm = Opened();
        Assert.False(vm.ShowEarlierTips);
        vm.GetsTips = true;
        Assert.True(vm.ShowEarlierTips);

        Work(vm, "TX", "75201");
        vm.GetsTips = false;
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.EarlierThisYear = new EarlierThisYear { PaidThrough = new DateTime(2026, 6, 30), GrossPay = 5000m, UsTipsReported = 100m };

        vm.OpenEdit(saved);
        Assert.False(vm.GetsTips);
        Assert.True(vm.ShowEarlierTips);

        vm.OpenAdd();
        Assert.False(vm.ShowEarlierTips);
    }

    [Fact]
    public void TypedTipFigureKeepsBoxesShownAfterUnticking()
    {
        var vm = Opened();
        vm.GetsTips = true;
        vm.EarlierTipsReported = "50";
        vm.GetsTips = false;
        Assert.True(vm.ShowEarlierTips);

        vm.EarlierTipsReported = string.Empty;
        Assert.True(vm.ShowEarlierTips);

        vm.OpenAdd();
        Assert.False(vm.ShowEarlierTips);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.EarlierQuarterUncollectedMedicare = "abc";
        Assert.True(vm.ShowEarlierTips);
        Assert.Contains(nameof(vm.ShowEarlierTips), changed);
    }

    #endregion

    #region Federal W-4

    [Fact]
    public void W4RoundTrips()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.W4FilingStatusIndex = 1;
        vm.W4MultipleJobs = true;
        vm.W4Dependents = "4000";
        vm.W4OtherIncome = "1200.5";
        vm.W4Deductions = "800";
        vm.W4ExtraWithholding = "25";
        vm.W4Exempt = true;
        vm.SaveCommand.Execute(null);

        UsW4 w4 = Company.Employees.Single().Us!.W4;
        Assert.Equal(UsW4Version.Form2020OrLater, w4.Version);
        Assert.Equal(UsFilingStatus.MarriedJointly, w4.FilingStatus);
        Assert.True(w4.MultipleJobs);
        Assert.Equal(4000m, w4.DependentsAmount);
        Assert.Equal(1200.5m, w4.OtherIncome);
        Assert.Equal(800m, w4.Deductions);
        Assert.Equal(25m, w4.ExtraWithholding);
        Assert.True(w4.Exempt);

        vm.OpenEdit(Company.Employees.Single());
        Assert.Equal(1, vm.W4FilingStatusIndex);
        Assert.True(vm.W4MultipleJobs);
        Assert.Equal("4000", vm.W4Dependents);
        Assert.Equal("1200.5", vm.W4OtherIncome);
        Assert.Equal("800", vm.W4Deductions);
        Assert.Equal("25", vm.W4ExtraWithholding);
        Assert.True(vm.W4Exempt);
    }

    [Fact]
    public void HiddenW4PanelIsNotValidated()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.W4Allowances = "abc";
        vm.SaveCommand.Execute(null);

        Assert.Single(Company.Employees);
    }

    #endregion

    #region State certificates

    [Fact]
    public void TheWorkStatesCertificateIsDrawnFromItsFields()
    {
        var vm = Opened();
        Work(vm, "CA", "90001");

        UsStateFormSection form = Assert.IsType<UsStateFormSection>(vm.WorkStateForm);
        Assert.Equal("CA", form.State);
        Assert.Equal("California withholding form", form.Title);
        Assert.Equal(string.Empty, form.Note);
        Assert.True(form.HasCommonFields);
        Assert.Equal(["filingStatus", "allowances", "deductions", "rate", "blind"], form.Fields.Select(f => f.Key).ToList());

        UsFormFieldRow status = Field(form, "filingStatus");
        Assert.True(status.IsChoice);
        Assert.Equal(["Single", "Married", "Head of household"], status.Options);
        Assert.Equal(0, status.SelectedIndex);

        UsFormFieldRow allowances = Field(form, "allowances");
        Assert.True(allowances.IsNumber);
        Assert.Equal("Allowances", allowances.Label);
        Assert.Equal("Line 1", allowances.Help);
        Assert.True(Field(form, "deductions").IsNumber);
        Assert.True(Field(form, "rate").IsNumber);
        Assert.True(Field(form, "blind").IsToggle);
        Assert.Null(vm.HomeStateForm);
    }

    [Fact]
    public void CertificateFieldsSaveAsInvariantTextAndLoadBack()
    {
        var vm = Opened();
        Work(vm, "CA", "90001");
        UsStateFormSection form = vm.WorkStateForm!;
        Field(form, "filingStatus").SelectedIndex = 2;
        Field(form, "allowances").Text = "2";
        Field(form, "deductions").Text = "1,500.50";
        Field(form, "rate").Text = "1.5";
        Field(form, "blind").IsOn = true;
        form.AdditionalWithholding = "25";
        vm.SaveCommand.Execute(null);

        UsStateForm saved = Company.Employees.Single().Us!.StateForm;
        Assert.Equal("headOfHousehold", saved.Fields["filingStatus"]);
        Assert.Equal("2", saved.Fields["allowances"]);
        Assert.Equal("1500.5", saved.Fields["deductions"]);
        Assert.Equal("1.5", saved.Fields["rate"]);
        Assert.Equal("true", saved.Fields["blind"]);
        Assert.Equal(25m, saved.AdditionalWithholding);
        Assert.False(saved.Exempt);

        vm.OpenEdit(Company.Employees.Single());
        form = vm.WorkStateForm!;
        Assert.Equal(2, Field(form, "filingStatus").SelectedIndex);
        Assert.Equal("2", Field(form, "allowances").Text);
        Assert.Equal("1500.5", Field(form, "deductions").Text);
        Assert.Equal("1.5", Field(form, "rate").Text);
        Assert.True(Field(form, "blind").IsOn);
        Assert.Equal("25", form.AdditionalWithholding);
        Assert.False(vm.HasChanges);

        Field(form, "rate").Text = "2";
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public void NumbersTypedInAnotherCultureSaveAsInvariantNumbers()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var vm = Opened();
            Work(vm, "CA", "90001");
            Field(vm.WorkStateForm, "deductions").Text = "1.234,5";
            Field(vm.WorkStateForm, "rate").Text = "1,5";
            vm.SaveCommand.Execute(null);

            UsStateForm saved = Company.Employees.Single().Us!.StateForm;
            Assert.Equal("1234.5", saved.Fields["deductions"]);
            Assert.Equal("1.5", saved.Fields["rate"]);
            Assert.Equal(1234.5m, saved.Number("deductions"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("allowances", "2.5", "Enter a whole number of 0 or more.")]
    [InlineData("deductions", "-5", "Enter an amount of 0 or more.")]
    [InlineData("rate", "150", "A percent cannot be more than 100.")]
    public void BadCertificateNumbersStopTheSaveOnTheTaxFormsTab(string key, string text, string error)
    {
        var vm = Opened();
        Work(vm, "CA", "90001");
        Field(vm.WorkStateForm, key).Text = text;

        vm.SaveCommand.Execute(null);

        Assert.Empty(Company.Employees);
        Assert.Equal(1, vm.SelectedTabIndex);
        Assert.Equal(error, vm.TaxFormsError);
    }

    [Fact]
    public void NoIncomeTaxStateHasNoCertificate()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");

        UsStateFormSection form = Assert.IsType<UsStateFormSection>(vm.WorkStateForm);
        Assert.Equal("Texas has no state income tax.", form.Note);
        Assert.Empty(form.Fields);
        Assert.False(form.HasCommonFields);
    }

    [Fact]
    public void AFederalW4StateSaysSoAndKeepsTheCommonBoxes()
    {
        UsStateRates utah = UsEngineTestData.State("UT");
        utah.UsesFederalW4 = true;
        var vm = Opened(Edition(utah));
        Work(vm, "UT", "84101");

        UsStateFormSection form = Assert.IsType<UsStateFormSection>(vm.WorkStateForm);
        Assert.Equal("Utah uses the federal W-4.", form.Note);
        Assert.Empty(form.Fields);
        Assert.True(form.HasCommonFields);

        form.AdditionalWithholding = "10";
        form.Exempt = true;
        vm.SaveCommand.Execute(null);
        UsStateForm saved = Company.Employees.Single().Us!.StateForm;
        Assert.Equal(10m, saved.AdditionalWithholding);
        Assert.True(saved.Exempt);
    }

    [Fact]
    public void NoWorkStateMeansNoCertificate()
    {
        var vm = Opened();
        Work(vm, string.Empty, string.Empty);

        Assert.Null(vm.WorkStateForm);
    }

    [Fact]
    public void MovingToAnotherStateStartsAFreshCertificate()
    {
        var vm = Opened();
        Work(vm, "CA", "90001");
        Field(vm.WorkStateForm, "allowances").Text = "3";
        vm.WorkStateForm!.AdditionalWithholding = "15";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        vm.OpenEdit(saved);
        Work(vm, "OH", "43215");
        Assert.Equal(string.Empty, vm.WorkStateForm!.AdditionalWithholding);
        vm.SaveCommand.Execute(null);

        Assert.Empty(saved.Us!.StateForm.Fields);
        Assert.Equal(0m, saved.Us.StateForm.AdditionalWithholding);
    }

    [Fact]
    public void MovingAwayAndBackKeepsTheSavedCertificate()
    {
        var vm = Opened();
        Work(vm, "CA", "90001");
        Field(vm.WorkStateForm, "allowances").Text = "3";
        vm.WorkStateForm!.AdditionalWithholding = "15";
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        vm.OpenEdit(saved);
        vm.WorkState = "OH";
        vm.WorkState = "CA";
        Assert.Equal("3", Field(vm.WorkStateForm, "allowances").Text);
        Assert.Equal("15", vm.WorkStateForm!.AdditionalWithholding);
        vm.SaveCommand.Execute(null);

        Assert.Equal("3", saved.Us!.StateForm.Fields["allowances"]);
        Assert.Equal(15m, saved.Us.StateForm.AdditionalWithholding);
    }

    [Fact]
    public void ReciprocityAddsTheHomeStatesCertificate()
    {
        // REV-415, page 10: Pennsylvania and New Jersey have a reciprocal agreement.
        UsStateRates newJersey = UsEngineTestData.State("NJ");
        newJersey.Reciprocity = ["PA"];
        var vm = Opened(Edition(newJersey));
        Work(vm, "PA", "19103");
        vm.HomeState = "NJ";
        Assert.Null(vm.HomeStateForm);

        vm.HomeStateCertificateFiled = true;
        UsStateFormSection home = Assert.IsType<UsStateFormSection>(vm.HomeStateForm);
        Assert.Equal("NJ", home.State);
        Assert.Equal("New Jersey withholding form", home.Title);
        Assert.Equal("New Jersey withholds for them instead of Pennsylvania.", home.Note);
        Assert.True(home.HasCommonFields);
        Field(home, "filingStatus").SelectedIndex = 1;
        home.AdditionalWithholding = "10";
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        UsStateForm filed = Assert.IsType<UsStateForm>(saved.Us!.HomeStateForm);
        Assert.Equal("married", filed.Fields["filingStatus"]);
        Assert.Equal(10m, filed.AdditionalWithholding);

        vm.OpenEdit(saved);
        Assert.Equal(1, Field(vm.HomeStateForm, "filingStatus").SelectedIndex);
        Assert.Equal("10", vm.HomeStateForm!.AdditionalWithholding);

        vm.HomeStateCertificateFiled = false;
        Assert.Null(vm.HomeStateForm);
    }

    [Fact]
    public void ResidentCreditAddsTheHomeStatesCertificateWithOrWithoutASetupRow()
    {
        // A made-up resident credit for the test's New York; the pay run withholds it whether or not setup has a New York row.
        UsStateRates newYork = UsEngineTestData.State("NY");
        newYork.ResidentCredit = true;
        var vm = Opened(Edition(newYork));
        Work(vm, "PA", "19103");
        vm.HomeState = "NY";

        UsStateFormSection home = Assert.IsType<UsStateFormSection>(vm.HomeStateForm);
        Assert.Equal("New York withholds the part of its tax above Pennsylvania's.", home.Note);
        Assert.False(vm.ShowHomeCertificate);
    }

    [Fact]
    public void AHomeStateNeitherRuleCoversHasNoCertificate()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.HomeState = "OH";
        vm.HomeStateCertificateFiled = true;

        Assert.Null(vm.HomeStateForm);
        vm.SaveCommand.Execute(null);
        Assert.Null(Company.Employees.Single().Us!.HomeStateForm);
    }

    [Fact]
    public void ALocalCertificateIsDrawnForEachStateOfTheChosenAreas()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");

        UsStateFormSection local = Assert.Single(vm.LocalForms);
        Assert.Equal("PA", local.State);
        Assert.Equal("Pennsylvania local tax form", local.Title);
        Assert.False(local.HasCommonFields);
        Field(local, "exempt").IsOn = true;
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.True(saved.Us!.LocalForms["PA"].Toggle("exempt"));

        vm.OpenEdit(saved);
        Assert.True(Field(Assert.Single(vm.LocalForms), "exempt").IsOn);

        // Ohio's areas have no local class with a certificate in this test.
        Work(vm, "OH", "43215");
        Assert.Empty(vm.LocalForms);
    }

    #endregion

    #region Deductions and flags

    [Fact]
    public void RetirementPlanTicksWithFourOhOneK()
    {
        var vm = Opened();
        Assert.False(vm.CoveredByRetirementPlan);

        vm.AddDeductionCommand.Execute(null);
        vm.DeductionRows[0].Kind = UsDeductionKind.Traditional401k;

        Assert.True(vm.CoveredByRetirementPlan);
    }

    [Fact]
    public void DeductionsSaveAndAPercentOverOneHundredIsRejected()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.AddDeductionCommand.Execute(null);
        vm.DeductionRows[0].Amount = "150";
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);
        Assert.Equal(2, vm.SelectedTabIndex);

        vm.DeductionRows[0].Amount = "5";
        vm.SaveCommand.Execute(null);
        UsDeduction saved = Assert.Single(Company.Employees.Single().Us!.Deductions);
        Assert.Equal(5m, saved.Amount);
        Assert.True(saved.IsPercentOfGross);
        Assert.True(Company.Employees.Single().Us!.RetirementPlan);
    }

    [Fact]
    public void EachHsaDeductionKeepsItsCoverage()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.AddDeductionCommand.Execute(null);
        UsDeductionRow row = vm.DeductionRows[0];
        Assert.False(row.IsHsa);

        row.Kind = UsDeductionKind.Hsa;
        Assert.True(row.IsHsa);
        Assert.Equal(["Self-only", "Family"], row.CoverageChoices);
        Assert.Equal(UsHsaCoverage.SelfOnly, row.HsaCoverage);
        row.CoverageIndex = 1;
        row.AmountModeIndex = 1;
        row.Amount = "100";
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.Equal(UsHsaCoverage.Family, Assert.Single(saved.Us!.Deductions).HsaCoverage);

        vm.OpenEdit(saved);
        Assert.Equal(UsHsaCoverage.Family, vm.DeductionRows[0].HsaCoverage);
        Assert.Equal(1, vm.DeductionRows[0].CoverageIndex);
        vm.Name = "Dana Jones";
        vm.SaveCommand.Execute(null);
        Assert.Equal(UsHsaCoverage.Family, Assert.Single(saved.Us.Deductions).HsaCoverage);
    }

    /// <summary>A made-up Washington with one program an employee can't leave and one they can.</summary>
    private static UsStateRates WashingtonWithCares()
    {
        UsStateRates washington = UsEngineTestData.State("WA", hasIncomeTax: false);
        washington.Programs =
        [
            new UsProgramRates { Code = "PFML", Name = "Washington Paid Family and Medical Leave", EmployeeRate = 0.008m },
            new UsProgramRates { Code = "WACARES", Name = "Washington Cares Fund", EmployeeRate = 0.0058m, EmployeeExemption = true },
        ];
        return washington;
    }

    [Fact]
    public void EachProgramExemptionTheWorkStateAllowsIsOfferedAndSaved()
    {
        var vm = Opened(Edition(WashingtonWithCares()));
        Work(vm, "PA", "19103");
        Assert.Empty(vm.ProgramExemptions);
        Assert.False(vm.HasProgramExemptions);

        Work(vm, "WA", "98101");
        UsProgramExemptionRow cares = Assert.Single(vm.ProgramExemptions);
        Assert.True(vm.HasProgramExemptions);
        Assert.Equal("Exempt from Washington Cares Fund", cares.Label);
        Assert.False(cares.IsExempt);

        cares.IsExempt = true;
        Assert.True(vm.HasChanges);
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.Equal(["WACARES"], saved.Us!.ProgramExemptions);

        vm.OpenEdit(saved);
        Assert.True(Assert.Single(vm.ProgramExemptions).IsExempt);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void SavingKeepsOtherStatesExemptionsAndDropsTheWorkStatesUntickedOnes()
    {
        var vm = Opened(Edition(WashingtonWithCares()));
        Work(vm, "WA", "98101");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();

        // New York's disability benefits code stays for a move back; Washington's PFML code can't be ticked here, so it goes.
        saved.Us!.ProgramExemptions = ["WACARES", "DBL", "PFML"];
        vm.OpenEdit(saved);
        vm.ProgramExemptions.Single().IsExempt = false;
        vm.SaveCommand.Execute(null);

        Assert.Equal(["DBL"], saved.Us.ProgramExemptions);
    }

    [Fact]
    public void Age55OrOlderSavesAndMeansFiftyOrOlderToo()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.Age55OrOlder = true;
        Assert.True(vm.Age50OrOlder);
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.True(saved.Us!.Age55OrOlder);
        Assert.True(saved.Us.Age50OrOlder);

        vm.OpenEdit(saved);
        Assert.True(vm.Age55OrOlder);
        vm.Age50OrOlder = false;
        Assert.False(vm.Age55OrOlder);
    }

    [Fact]
    public void EarlierRowsFollowTheTablesIncomeTax()
    {
        var vm = Opened();
        vm.SelectedTabIndex = 4;
        Work(vm, "TX", "75201");
        List<string> codes = vm.EarlierTaxRows.Select(r => r.Code).ToList();
        Assert.DoesNotContain("state:TX", codes);
        Assert.Contains("sui:TX", codes);

        Work(vm, "CA", "90001");
        Assert.Contains("state:CA", vm.EarlierTaxRows.Select(r => r.Code));
    }

    /// <summary>A made-up Washington with a program of each kind: both sides pay, the employee alone with an exemption, and the employer alone.</summary>
    private static UsStateRates WashingtonPrograms()
    {
        UsStateRates washington = UsEngineTestData.State("WA", hasIncomeTax: false);
        washington.Programs =
        [
            new UsProgramRates { Code = "PFML", Name = "Paid Family and Medical Leave", EmployeeRate = 0.0074m, EmployerRate = 0.0026m },
            new UsProgramRates { Code = "WACARES", Name = "Cares Fund", EmployeeRate = 0.0058m, EmployeeExemption = true },
            new UsProgramRates { Code = "WC", Name = "Workers' fund", EmployerRate = 0.001m },
        ];
        return washington;
    }

    [Fact]
    public void EachWorkStateProgramHasAnEarlierRowWithTheSharesItTakes()
    {
        var vm = Opened(Edition(WashingtonPrograms()));
        Work(vm, "WA", "98101");
        vm.SelectedTabIndex = 4;

        EarlierTaxRow both = Assert.Single(vm.EarlierTaxRows, r => r.Code == "program:WA:PFML");
        Assert.Equal("Paid Family and Medical Leave", both.Label);
        Assert.True(both.HasEmployerShare);
        Assert.False(both.EmployerOnly);
        EarlierTaxRow employee = Assert.Single(vm.EarlierTaxRows, r => r.Code == "program:WA:WACARES");
        Assert.False(employee.HasEmployerShare);
        EarlierTaxRow employer = Assert.Single(vm.EarlierTaxRows, r => r.Code == "program:WA:WC");
        Assert.True(employer.EmployerOnly);
        Assert.False(employer.HasEmployerShare);

        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 6, 30));
        both.TaxableWages = "40000";
        both.Withheld = "296";
        both.Employer = "104";
        employer.Withheld = "40";
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        UsTaxAmount pfml = Assert.Single(saved.EarlierThisYear!.UsTaxes, t => t.Code == "program:WA:PFML");
        Assert.Equal((40000m, 296m, 104m), (pfml.TaxableWages, pfml.Withheld, pfml.Employer));
        UsTaxAmount fund = Assert.Single(saved.EarlierThisYear.UsTaxes, t => t.Code == "program:WA:WC");
        Assert.Equal((0m, 40m), (fund.Withheld, fund.Employer));

        vm.OpenEdit(saved);
        vm.SelectedTabIndex = 4;
        Assert.Equal("104", vm.EarlierTaxRows.Single(r => r.Code == "program:WA:PFML").Employer);
        Assert.Equal("40", vm.EarlierTaxRows.Single(r => r.Code == "program:WA:WC").Withheld);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public void AProgramTheEmployeeIsExemptFromHasNoEarlierRow()
    {
        var vm = Opened(Edition(WashingtonPrograms()));
        Work(vm, "WA", "98101");
        vm.ProgramExemptions.Single().IsExempt = true;
        vm.SelectedTabIndex = 4;

        Assert.DoesNotContain(vm.EarlierTaxRows, r => r.Code == "program:WA:WACARES");
        Assert.Contains(vm.EarlierTaxRows, r => r.Code == "program:WA:PFML");
    }

    [Fact]
    public void TheHomeStateHasAnEarlierRowWhenItWithholdsToo()
    {
        UsStateRates california = UsEngineTestData.State("CA");
        california.ResidentCredit = true;
        var vm = Opened(Edition(california));
        Work(vm, "TX", "75201");
        vm.HomeState = "CA";
        vm.SelectedTabIndex = 4;

        EarlierTaxRow home = Assert.Single(vm.EarlierTaxRows, r => r.Code == "state:CA");
        Assert.Equal("California income tax", home.Label);

        vm.HomeState = "TX";
        vm.SelectedTabIndex = 0;
        vm.SelectedTabIndex = 4;
        Assert.DoesNotContain(vm.EarlierTaxRows, r => r.Code == "state:CA");
    }

    [Fact]
    public void AStatewideLocalTaxHasAnEarlierRowWithoutAPickedArea()
    {
        UsPayrollRateTable edition = Edition(UsEngineTestData.State("OR"));
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "OR-STT", State = "OR", Name = "Oregon statewide transit tax", Kind = "statewide", ResidentRate = 0.001m, CollectorId = "OR-DOR",
        });
        UsPayrollRateService rates = UsTestPayroll.Rates(edition);
        rates.GetAll();
        var vm = new UsEmployeeModalViewModel(new EditionLocalAreas(rates, UsTestPayroll.AreasDate), rates, UsTestPayroll.AreasDate,
            new FakeStates(new FakeStateWithholding("OR", 0.05m)), new FakeLocals(new OrLocalTax()), new UsCensusGeocoder(_census));
        vm.OpenAdd();
        vm.Name = "Dana Smith";
        vm.PayRate = "52000";
        Work(vm, "OR", "97201");
        vm.SelectedTabIndex = 4;

        EarlierTaxRow transit = Assert.Single(vm.EarlierTaxRows, r => r.Code == "local:OR-STT");
        Assert.Equal("Oregon statewide transit tax", transit.Label);
    }

    [Fact]
    public void TheEmployerHsaRowShowsOnlyWithAnHsaAndSaves()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.SelectedTabIndex = 4;
        Assert.False(vm.ShowEarlierEmployerHsa);

        vm.SelectedTabIndex = 2;
        vm.EmployerHsa = "50";
        vm.SelectedTabIndex = 4;
        Assert.True(vm.ShowEarlierEmployerHsa);

        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 6, 30));
        vm.EarlierEmployerHsa = "1300";
        vm.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single();
        Assert.Equal(1300m, saved.EarlierThisYear!.EmployerHsa);
        vm.OpenEdit(saved);
        Assert.Equal("1300", vm.EarlierEmployerHsa);
    }

    [Fact]
    public void ASavedEarlierFigureTheFormNoLongerOffersStaysOnScreenAndIsSaved()
    {
        var vm = Opened();
        Work(vm, "TX", "75201");
        vm.SaveCommand.Execute(null);
        Employee saved = Company.Employees.Single();
        saved.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 5, 31),
            GrossPay = 20000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "local:OR-STT", TaxableWages = 20000m, Withheld = 20m },
                new UsTaxAmount { Code = "sui:NJ", TaxableWages = 20000m, Withheld = 300m },
            ],
        };

        vm.OpenEdit(saved);
        vm.SelectedTabIndex = 4;
        EarlierTaxRow transit = Assert.Single(vm.EarlierTaxRows, r => r.Code == "local:OR-STT");
        Assert.Equal("20", transit.Withheld);
        EarlierTaxRow newJersey = Assert.Single(vm.EarlierTaxRows, r => r.Code == "sui:NJ");
        Assert.Equal("New Jersey unemployment tax", newJersey.Label);
        Assert.Equal("300", newJersey.Withheld);
        vm.SaveCommand.Execute(null);

        EarlierThisYear earlier = saved.EarlierThisYear!;
        Assert.Equal(20m, earlier.EmployeeShare(earlier.UsTaxes.Single(t => t.Code == "local:OR-STT")));
        UsTaxAmount unemployment = earlier.UsTaxes.Single(t => t.Code == "sui:NJ");
        Assert.Equal((0m, 300m), (earlier.EmployeeShare(unemployment), earlier.EmployerShare(unemployment)));
    }

    [Fact]
    public void AFormTheEngineCantPayYetStillGetsItsEarlierRows()
    {
        var vm = Opened(states: new FakeStates(new FakeStateWithholding("CA", 0.01m, implemented: false)));
        Work(vm, "CA", "94105");
        vm.SelectedTabIndex = 4;

        Assert.Contains(vm.EarlierTaxRows, r => r.Code == "state:CA");
    }

    [Fact]
    public void AFaultInTheTrialPayIsLoggedAndTheEmployeeStillSaves()
    {
        var log = new RecordingErrorLogger();
        var vm = Opened(states: new FakeStates(new FaultyState("CA")), log: log);

        Work(vm, "CA", "94105");
        vm.SaveCommand.Execute(null);

        Assert.False(vm.IsOpen);
        Assert.Equal("CA", Company.Employees.Single().Us!.WorkAddress.State);
        Assert.NotEmpty(log.Errors);
        Assert.All(log.Errors, e => Assert.IsType<InvalidOperationException>(e.Exception));
    }

    [Fact]
    public void ARepeatingTrialPayFaultIsLoggedOncePerOpen()
    {
        var log = new RecordingErrorLogger();
        var vm = Opened(states: new FakeStates(new FaultyState("CA")), log: log);

        vm.WorkState = "CA";
        foreach (string typed in new[] { "9", "94", "941", "9410", "94105" })
        {
            vm.WorkZip = typed;
        }

        Assert.Single(log.Errors);
        vm.OpenAdd();
        vm.WorkState = "CA";
        Assert.Equal(2, log.Errors.Count);
    }

    [Fact]
    public void ASalariedEmployeesEarlierQualifiedOvertimeReachesW2Box12()
    {
        UsPayrollRateTable edition = Edition(UsEngineTestData.State("TX", hasIncomeTax: false));
        var vm = Opened(edition);
        vm.Ssn = "123-45-6789";
        Work(vm, "TX", "75201");
        Assert.True(vm.IsSalaried);
        vm.SelectedTabIndex = 4;

        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 6, 30));
        vm.EarlierGrossPay = "30000";
        vm.EarlierQualifiedOvertime = "1200";
        vm.SaveCommand.Execute(null);

        Assert.Equal(1200m, Company.Employees.Single().EarlierThisYear!.QualifiedOvertime);
        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Company, 2026, UsTestPayroll.Rates(edition)));
        Assert.Equal(1200m, w2.Box12.Single(b => b.Code == "TT").Amount);
    }

    /// <summary>New Jersey with its employee unemployment rate, the UI/WF/SWF share on NJ-WT's box 14.</summary>
    private static UsStateRates NewJerseyEmployeeUnemployment()
    {
        UsStateRates newJersey = UsEngineTestData.State("NJ");
        newJersey.Unemployment.EmployeeRate = 0.00425m;
        return newJersey;
    }

    private Employee SavedWithEarlierUnemployment(UsPayrollRateTable edition, string employee, string employer)
    {
        var vm = Opened(edition);
        vm.Ssn = "123-45-6789";
        Work(vm, "NJ", "07102");
        vm.SelectedTabIndex = 4;
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 5, 31));
        vm.EarlierGrossPay = "10000";
        EarlierTaxRow unemployment = vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ");
        unemployment.TaxableWages = "10000";
        unemployment.Withheld = employee;
        unemployment.Employer = employer;
        vm.EarlierQuarterGrossPay = "10000";
        vm.SaveCommand.Execute(null);
        return Company.Employees.Single();
    }

    [Fact]
    public void AQuarterTaxLeftBlankTakesTheYearsFigureInProportionToTheQuartersPay()
    {
        var vm = Opened(Edition(NewJerseyEmployeeUnemployment()));
        vm.Ssn = "123-45-6789";
        Work(vm, "NJ", "07102");
        vm.SelectedTabIndex = 4;
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 5, 31));
        vm.EarlierGrossPay = "10000";
        EarlierTaxRow unemployment = vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ");
        unemployment.TaxableWages = "10000";
        unemployment.Withheld = "42.50";
        unemployment.Employer = "300";
        Assert.True(vm.ShowEarlierQuarter);
        vm.EarlierQuarterGrossPay = "2500";
        vm.EarlierQuarterTaxRows.Single(r => r.Code == "sui:NJ").Employer = "80";
        vm.SaveCommand.Execute(null);

        UsTaxAmount quarter = Company.Employees.Single().EarlierThisYear!.UsQuarter!.UsTaxes.Single(t => t.Code == "sui:NJ");
        Assert.Equal((2500m, 10.63m, 80m), (quarter.TaxableWages, quarter.Withheld, quarter.Employer));
    }

    [Fact]
    public void AnUnemploymentTaxTheEmployeeAlsoPaysHasABoxForEachShare()
    {
        var vm = Opened(Edition(NewJerseyEmployeeUnemployment()));
        Work(vm, "NJ", "07102");
        vm.SelectedTabIndex = 4;
        EarlierTaxRow both = Assert.Single(vm.EarlierTaxRows, r => r.Code == "sui:NJ");
        Assert.True(both.HasEmployerShare);
        Assert.False(both.EmployerOnly);

        Work(vm, "TX", "75201");
        EarlierTaxRow employer = Assert.Single(vm.EarlierTaxRows, r => r.Code == "sui:TX");
        Assert.True(employer.EmployerOnly);
        Assert.False(employer.HasEmployerShare);
    }

    [Fact]
    public void AnEarlierEmployeeUnemploymentShareReachesTheW2TheStatesReportAndThePayStub()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, "42.50", "300");
        UsPayrollRateService rates = UsTestPayroll.Rates(edition);

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Company, 2026, rates));
        Assert.Equal(42.50m, w2.Box14.Single(b => b.Label == "NJ UI/WF/SWF").Amount);
        var quarter = UsFormFigures.StateQuarter(Company, "NJ", 2026, 2, UsFormKind.StateUnemployment, rates);
        Assert.Equal(42.50m, quarter.Single(l => l.Line == "unemployment employee tax").Amount);
        Assert.Equal(300m, quarter.Single(l => l.Line == "unemployment tax").Amount);
        UsYearToDate yearToDate = UsYearToDate.For(Company, saved, new DateTime(2026, 6, 12), null);
        Assert.Equal((42.50m, 300m), (yearToDate.EmployeeFor("sui:NJ"), yearToDate.EmployerFor("sui:NJ")));

        var line = new PayRunLine
        {
            EmployeeId = saved.Id, EmployeeName = saved.Name, BasePay = 2000m, GrossPay = 2000m, NetPay = 1991.50m,
            Us = new UsPayLine { Taxes = [new UsTaxLine { Code = "sui:NJ", Name = "NJ unemployment", Employee = 8.50m, Employer = 60m }] },
        };
        var run = new PayRun { Id = "PR-0001", PayDate = new DateTime(2026, 6, 12), Status = PayRunStatus.Approved, Lines = [line] };
        Company.PayRuns.Add(run);
        Assert.Contains("NJ unemployment | $8.50 | $51.00", UsPayStubPdfRenderer.Lines(Company, run, line));
    }

    [Fact]
    public void AnEarlierEmployeeUnemploymentShareWithNoEmployerShareStaysTheEmployees()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, "42.50", string.Empty);

        UsW2 w2 = Assert.Single(UsFormFigures.W2s(Company, 2026, UsTestPayroll.Rates(edition)));
        Assert.Equal(42.50m, w2.Box14.Single(b => b.Label == "NJ UI/WF/SWF").Amount);
        UsYearToDate yearToDate = UsYearToDate.For(Company, saved, new DateTime(2026, 6, 12), null);
        Assert.Equal((42.50m, 0m), (yearToDate.EmployeeFor("sui:NJ"), yearToDate.EmployerFor("sui:NJ")));
    }

    [Fact]
    public void AnOlderFilesOneUnemploymentFigureOpensAndSavesAsTheEmployers()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, string.Empty, string.Empty);
        saved.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026, PaidThrough = new DateTime(2026, 5, 31), GrossPay = 10000m,
            UsTaxes = [new UsTaxAmount { Code = "sui:NJ", TaxableWages = 10000m, Withheld = 300m }],
        };

        var vm = Opened(edition);
        vm.OpenEdit(saved);
        vm.SelectedTabIndex = 4;
        EarlierTaxRow unemployment = vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ");
        Assert.Equal((string.Empty, "300"), (unemployment.Withheld, unemployment.Employer));

        vm.Name = "Dana Jones";
        vm.SaveCommand.Execute(null);
        UsYearToDate yearToDate = UsYearToDate.For(Company, saved, new DateTime(2026, 6, 12), null);
        Assert.Equal((0m, 300m), (yearToDate.EmployeeFor("sui:NJ"), yearToDate.EmployerFor("sui:NJ")));
    }

    [Fact]
    public void AnEmployerShareKeptWhenTheyMoveStateStaysTheEmployers()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, string.Empty, "300");
        var vm = Opened(edition);
        vm.OpenEdit(saved);

        Work(vm, "TX", "75201");
        vm.SaveCommand.Execute(null);

        EarlierThisYear earlier = saved.EarlierThisYear!;
        UsTaxAmount unemployment = earlier.UsTaxes.Single(t => t.Code == "sui:NJ");
        Assert.Equal((0m, 300m), (earlier.EmployeeShare(unemployment), earlier.EmployerShare(unemployment)));
    }

    [Fact]
    public void EachShareStaysInItsOwnBoxThroughAMoveAndBack()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, string.Empty, "300");
        var vm = Opened(edition);
        vm.OpenEdit(saved);

        Work(vm, "TX", "75201");
        Assert.Equal("300", vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ").Withheld);
        Work(vm, "NJ", "07102");

        EarlierTaxRow unemployment = vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ");
        Assert.Equal((string.Empty, "300"), (unemployment.Withheld, unemployment.Employer));
    }

    [Fact]
    public void AKeptRowKeepsABoxForEveryShareTyped()
    {
        UsPayrollRateTable edition = Edition(NewJerseyEmployeeUnemployment());
        Employee saved = SavedWithEarlierUnemployment(edition, string.Empty, "300");
        var vm = Opened(edition);
        vm.OpenEdit(saved);
        vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ").Withheld = "42.50";

        Work(vm, "TX", "75201");

        EarlierTaxRow kept = vm.EarlierTaxRows.Single(r => r.Code == "sui:NJ");
        Assert.True(kept.HasEmployerShare);
        Assert.Equal(("42.50", "300"), (kept.Withheld, kept.Employer));
    }

    [Fact]
    public void ALocalTaxWithAnEmployerShareHasABoxForIt()
    {
        UsPayrollRateTable edition = Edition(UsEngineTestData.State("CO"));
        edition.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "CO-DENVER", State = "CO", Name = "Denver", Kind = "city", CollectorId = "CO-DENVER",
            Parameters = System.Text.Json.JsonDocument.Parse("""{ "employeeAmount": 5.75, "employerAmount": 4.00 }""").RootElement,
        });
        edition.Zips["80202"] = ["CO-DENVER"];
        edition.ZipMajority["80202"] = ["CO-DENVER"];
        var vm = Opened(edition);
        Work(vm, "CO", "80202");
        vm.SelectedTabIndex = 4;

        EarlierTaxRow denver = Assert.Single(vm.EarlierTaxRows, r => r.Code == "local:CO-DENVER");
        Assert.True(denver.HasEmployerShare);
        vm.EarlierPaidUpTo = new DateTimeOffset(new DateTime(2026, 6, 30));
        denver.Withheld = "34.50";
        denver.Employer = "24";
        vm.SaveCommand.Execute(null);

        UsTaxAmount saved = Company.Employees.Single().EarlierThisYear!.UsTaxes.Single(t => t.Code == "local:CO-DENVER");
        Assert.Equal((34.50m, 24m), (saved.Withheld, saved.Employer));

        Work(vm, "PA", "19103");
        Assert.False(vm.EarlierTaxRows.Single(r => r.Code == "local:PA-510101").HasEmployerShare);
    }

    #endregion

    #region Sick leave

    [Fact]
    public void SickLeaveOffSavesNull()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SaveCommand.Execute(null);

        Assert.Null(Company.Employees.Single().Us!.SickLeave);
    }

    [Fact]
    public void SickLeaveOnSavesTheDefaults()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SickLeaveOn = true;
        vm.SaveCommand.Execute(null);

        UsSickLeave sick = Company.Employees.Single().Us!.SickLeave!;
        Assert.Equal(UsSickAccrual.PerHoursWorked, sick.Mode);
        Assert.Equal(1m, sick.HoursEarned);
        Assert.Equal(30m, sick.PerHoursWorked);
        Assert.Null(sick.Cap);
        Assert.Equal(0m, sick.OpeningBalance);
    }

    [Fact]
    public void SickLeaveNeedsARate()
    {
        var vm = Opened();
        Work(vm, "PA", "19103");
        vm.SickLeaveOn = true;
        vm.SickPerHoursWorked = "0";
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);
        Assert.Equal(3, vm.SelectedTabIndex);
        Assert.NotEmpty(vm.SickLeaveError);

        vm.SickPerHoursWorked = "40";
        vm.SickModeIndex = 1;
        vm.SickHoursEachPeriod = string.Empty;
        vm.SaveCommand.Execute(null);
        Assert.Empty(Company.Employees);

        vm.SickHoursEachPeriod = "2";
        vm.SaveCommand.Execute(null);
        Assert.Equal(2m, Company.Employees.Single().Us!.SickLeave!.HoursEarned);
    }

    #endregion

    /// <summary>A state class that only draws a certificate.</summary>
    private sealed class FormState(string state, IReadOnlyList<UsStateFormField> fields) : IUsStateWithholding
    {
        public string State => state;

        public bool IsImplemented => true;

        public IReadOnlyList<UsStateFormField> FormFields => fields;

        public decimal Withhold(UsStateWithholdingInput input) => 0m;
    }

    /// <summary>A state class with a fault, which throws on every pay.</summary>
    private sealed class FaultyState(string state) : IUsStateWithholding
    {
        public string State => state;

        public bool IsImplemented => true;

        public IReadOnlyList<UsStateFormField> FormFields => [];

        public decimal Withhold(UsStateWithholdingInput input) => throw new InvalidOperationException("A fault in the state class.");
    }

    /// <summary>State classes that fail to load, so the window can't fill in its forms.</summary>
    private sealed class BrokenStates : IUsStateWithholdingSource
    {
        public IUsStateWithholding For(string state) => throw new InvalidOperationException("The state classes did not load.");
    }

    private sealed class RecordingErrorLogger : IErrorLogger
    {
        public List<(Exception Exception, string? Context)> Errors { get; } = [];

        public void LogError(Exception exception, ErrorCategory category, string? context = null, string callerFile = "", int callerLine = 0,
            string callerMember = "") => Errors.Add((exception, context));

        public void LogError(string message, ErrorCategory category, string? context = null, string? code = null, string callerFile = "",
            int callerLine = 0, string callerMember = "") { }

        public void LogWarning(string message, string? context = null, ErrorCategory category = ErrorCategory.Unknown, string? code = null,
            string callerFile = "", int callerLine = 0, string callerMember = "") { }

        public void LogInfo(string message) { }

        public void LogDebug(string message) { }

        public IReadOnlyList<ErrorLogEntry> GetRecentErrors(int count = 50) => [];

        public event EventHandler<ErrorLogEntry>? ErrorLogged { add { } remove { } }
    }

    /// <summary>A local tax class that only draws a certificate.</summary>
    private sealed class FormLocal(string state, IReadOnlyList<UsStateFormField> fields) : IUsLocalTax
    {
        public string State => state;

        public bool IsImplemented => true;

        public IReadOnlyList<UsStateFormField> FormFields => fields;

        public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input) => [];
    }
}

using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.EInvoicing.Romania;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Settings › E-invoicing: what the tab shows, how its edits are saved or dropped, and where its secrets go.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public class SettingsEInvoicingTests
{
    private const string Token = "KSEF-TOKEN-FROM-THE-TAB";

    private static CompanyData CompanyIn(string country, string? vatNumber = "5252870341")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        if (vatNumber != null)
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = country, IsHome = true, Number = vatNumber });
        return data;
    }

    private static EInvoicingSettingsViewModel Loaded(CompanyData data, bool fileHasPassword = true, bool hasPremium = true)
    {
        var vm = new EInvoicingSettingsViewModel { OpenUpgrade = _ => { } };
        vm.Load(data, fileHasPassword, hasPremium);
        return vm;
    }

    #region Visibility

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void TheTabIsHiddenOutsideTheEightCountries(string country)
    {
        using var scope = new EInvoicingScope();
        foreach (var each in EInvoiceCountries.All)
            EInvoicingRelease.Set(each, true);

        var settings = new SettingsModalViewModel();
        settings.LoadEInvoicingSettings(CompanyIn(country));

        Assert.False(settings.IsEInvoicingTabVisible);
        Assert.False(settings.EInvoicing.HasChanges);
    }

    [Fact]
    public void TheTabShowsOnlyWhereTheCountrysSwitchIsOn()
    {
        using var scope = new EInvoicingScope();
        var settings = new SettingsModalViewModel();

        settings.LoadEInvoicingSettings(CompanyIn("Germany"));
        Assert.True(settings.IsEInvoicingTabVisible);

        EInvoicingRelease.Set(EInvoiceCountry.Poland, false);
        settings.LoadEInvoicingSettings(CompanyIn("Poland"));
        Assert.False(settings.IsEInvoicingTabVisible);

        EInvoicingRelease.Set(EInvoiceCountry.Poland, true);
        settings.LoadEInvoicingSettings(CompanyIn("Poland"));
        Assert.True(settings.IsEInvoicingTabVisible);
        Assert.True(settings.EInvoicing.IsPoland);
        Assert.Equal("KSeF", settings.EInvoicing.SystemName);
    }

    [Fact]
    public void TheTabSitsBeforeInvoices()
    {
        Assert.Equal((int)SettingsTab.MobileApp + 1, (int)SettingsTab.EInvoicing);
        Assert.Equal((int)SettingsTab.EInvoicing + 1, (int)SettingsTab.Invoices);
    }

    [Fact]
    public void AnEditCountsAsAnUnsavedChangeInTheSettingsWindow()
    {
        using var scope = new EInvoicingScope();
        var settings = new SettingsModalViewModel();
        settings.LoadEInvoicingSettings(CompanyIn("Italy"));
        Assert.False(settings.EInvoicing.HasChanges);

        settings.EInvoicing.SelectedRegime = settings.EInvoicing.RegimeChoices.First(c => c.Value == "RF19");

        Assert.True(settings.HasUnsavedChanges);
    }

    #endregion

    #region Load, change, revert and save for each country

    [Theory]
    [InlineData(EInvoiceCountry.Poland, "Poland")]
    [InlineData(EInvoiceCountry.Hungary, "Hungary")]
    [InlineData(EInvoiceCountry.Italy, "Italy")]
    [InlineData(EInvoiceCountry.Greece, "Greece")]
    [InlineData(EInvoiceCountry.Romania, "Romania")]
    [InlineData(EInvoiceCountry.Croatia, "Croatia")]
    [InlineData(EInvoiceCountry.Slovakia, "Slovakia")]
    [InlineData(EInvoiceCountry.Germany, "Germany")]
    public void EachCountryLoadsChangesRevertsAndSaves(EInvoiceCountry country, string name)
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(country, true);
        var data = CompanyIn(name);
        var vm = Loaded(data);

        Assert.True(vm.IsAvailable);
        Assert.Equal(country, vm.Country);
        Assert.False(vm.HasChanges);
        Assert.Null(data.Settings.EInvoicing);

        Edit(vm, country);
        Assert.True(vm.HasChanges);

        vm.Revert();
        Assert.False(vm.HasChanges);
        Assert.Null(vm.StartDate);
        Assert.Null(data.Settings.EInvoicing);

        Edit(vm, country);
        Assert.True(vm.Save());

        Assert.False(vm.HasChanges);
        var saved = data.Settings.EInvoicing!.For(country)!;
        Assert.Equal(new DateTime(2027, 2, 1), saved.StartDate);
        CheckSaved(data, country);
    }

    private static void Edit(EInvoicingSettingsViewModel vm, EInvoiceCountry country)
    {
        vm.StartDate = new DateTimeOffset(new DateTime(2027, 2, 1));
        switch (country)
        {
            case EInvoiceCountry.Poland:
                vm.KsefToken = Token;
                vm.FetchIncoming = false;
                break;
            case EInvoiceCountry.Hungary:
                vm.NavLogin = "techuser1";
                vm.HungaryTaxNumber = "12345676-2-41";
                break;
            case EInvoiceCountry.Italy:
                vm.SelectedRegime = vm.RegimeChoices.First(c => c.Value == "RF19");
                vm.SmtpServer = "smtps.pec.aruba.it : 465";
                break;
            case EInvoiceCountry.Greece:
                vm.SelectedBranch = vm.BranchChoices.First(c => c.Value == 2);
                vm.SelectedExpenseType = vm.ExpenseTypeChoices.First(c => c.Value == "E3_585_014");
                break;
            case EInvoiceCountry.Romania:
                vm.SelectedCounty = vm.CountyChoices.First(c => c.Value == "RO-CJ");
                break;
            case EInvoiceCountry.Croatia:
                vm.PremisesMark = "ZG1";
                vm.DeviceMark = "1";
                vm.NewOperatorName = "Ana Horvat";
                vm.NewOperatorOib = "38429170652";
                vm.AddOperatorCommand.Execute(null);
                break;
            case EInvoiceCountry.Slovakia:
                vm.Ico = "12345678";
                vm.PeppolAddress = "0245:2023456787";
                break;
            case EInvoiceCountry.Germany:
                vm.SelectedGermanFormat = vm.GermanFormatChoices.First(c => c.Value == GermanEInvoiceFormat.XRechnungUbl);
                vm.SaveFolder = @"C:\Rechnungen";
                break;
        }
    }

    private static void CheckSaved(CompanyData data, EInvoiceCountry country)
    {
        var eInvoicing = data.Settings.EInvoicing!;
        var identity = data.Settings.Company.EInvoicing;
        switch (country)
        {
            case EInvoiceCountry.Poland:
                Assert.Equal(Token, eInvoicing.Credentials.KsefToken);
                Assert.False(eInvoicing.Poland!.FetchIncoming);
                break;
            case EInvoiceCountry.Hungary:
                Assert.Equal("techuser1", eInvoicing.Hungary!.Login);
                Assert.Equal("12345676-2-41", identity!.NationalTaxId);
                break;
            case EInvoiceCountry.Italy:
                Assert.Equal("RF19", eInvoicing.Italy!.RegimeFiscale);
                Assert.Equal("smtps.pec.aruba.it", eInvoicing.Italy.SmtpHost);
                Assert.Equal(465, eInvoicing.Italy.SmtpPort);
                break;
            case EInvoiceCountry.Greece:
                Assert.Equal(2, eInvoicing.Greece!.Branch);
                Assert.Equal("E3_585_014", eInvoicing.Greece.ExpenseType);
                break;
            case EInvoiceCountry.Romania:
                Assert.Equal("RO-CJ", identity!.Subdivision);
                break;
            case EInvoiceCountry.Croatia:
                var croatia = eInvoicing.Croatia!;
                Assert.Equal("ZG1", croatia.CurrentPremises);
                Assert.Contains(croatia.Premises, p => p.Mark == "ZG1" && p.Devices.Contains("1"));
                Assert.Equal("38429170652", croatia.CurrentOperatorOib);
                Assert.Single(croatia.Operators);
                break;
            case EInvoiceCountry.Slovakia:
                Assert.Equal("12345678", identity!.LegalRegistrationId);
                Assert.Equal("0245", identity.ElectronicAddressScheme);
                Assert.Equal("2023456787", identity.ElectronicAddress);
                break;
            case EInvoiceCountry.Germany:
                Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, eInvoicing.Germany!.DefaultFormat);
                Assert.Equal(@"C:\Rechnungen", eInvoicing.Germany.SaveFolder);
                break;
        }
    }

    [Fact]
    public void SavingKeepsWhatTheOutboxWroteWhileTheTabWasOpen()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);
        var data = CompanyIn("Hungary");
        data.Settings.EInvoicing = new EInvoicingSettings { Hungary = new HungaryEInvoiceSettings { Enabled = true, Login = "old" } };
        var vm = Loaded(data);

        var accepted = new DateTime(2027, 3, 1, 9, 41, 0);
        data.Settings.EInvoicing.Hungary.LastAcceptedAt = accepted;
        vm.NavLogin = "new";
        vm.Save();

        Assert.Equal("new", data.Settings.EInvoicing.Hungary.Login);
        Assert.Equal(accepted, data.Settings.EInvoicing.Hungary.LastAcceptedAt);
    }

    [Fact]
    public void TheVatNumberIsKeptOnTheHomeRegistration()
    {
        var data = CompanyIn("Italy", "IT01234567890");
        var vm = Loaded(data);

        Assert.Equal("IT01234567890", vm.VatNumber);
        vm.VatNumber = "IT09876543210";
        vm.Save();

        Assert.Equal("IT09876543210", data.Settings.Company.SalesTaxRegistrations.Single().Number);
    }

    [Fact]
    public void WithoutAHomeRegistrationTheVatNumberCantBeEdited()
    {
        var vm = Loaded(CompanyIn("Italy", vatNumber: null));

        Assert.False(vm.CanEditVatNumber);
        Assert.True(vm.NeedsHomeRegistration);
    }

    #endregion

    #region Secrets

    [Fact]
    public void SecretsAreSavedOnlyThroughTheCredentialStore()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Poland, true);
        var data = CompanyIn("Poland");
        var vm = Loaded(data);

        vm.KsefToken = Token;
        Assert.True(vm.SecretsChanged);
        Assert.False(vm.NeedsPasswordToSave);
        vm.Save();

        Assert.Equal(Token, data.Settings.EInvoicing!.Credentials.KsefToken);
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(data.Settings.EInvoicing.Poland));
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(data.Settings.Company));
    }

    [Fact]
    public void AFileWithoutAPasswordKeepsNoSecret()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Poland, true);
        var data = CompanyIn("Poland");
        var vm = Loaded(data, fileHasPassword: false);
        var asked = 0;
        vm.PasswordNeeded += () => asked++;

        vm.KsefToken = Token;
        Assert.True(vm.NeedsPasswordToSave);
        Assert.True(vm.NeedsPasswordNotice);

        vm.Save();
        Assert.Null(data.Settings.EInvoicing?.Credentials.KsefToken);

        vm.AddPasswordCommand.Execute(null);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void TheSettingsWindowAsksForAPasswordBeforeSavingASecret()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Slovakia, true);
        var settings = new SettingsModalViewModel();
        settings.LoadEInvoicingSettings(CompanyIn("Slovakia"));

        settings.EInvoicing.B2BrouterApiKey = "b2b-key";

        Assert.True(settings.EInvoicing.NeedsPasswordToSave);
        Assert.False(settings.HasPassword);
    }

    [Fact]
    public void ACertificateIsKeptWithItsPasswordAndNamedFromTheFile()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);
        var data = CompanyIn("Croatia", "72315083424");
        var vm = Loaded(data);
        var (file, password) = SelfSigned("FISKAL 1");

        vm.FiscalCertificate!.SetFile(file);
        Assert.Null(vm.FiscalCertificate.Info);
        vm.FiscalCertificate.Password = password;

        Assert.Equal("FISKAL 1", vm.FiscalCertificate.Name);
        Assert.NotNull(vm.FiscalCertificate.ValidText);
        vm.Save();

        Assert.Equal(file, data.Settings.EInvoicing!.Credentials.FiscalCertificate);
        Assert.Equal(password, data.Settings.EInvoicing.Credentials.FiscalCertificatePassword);
        Assert.Equal("FISKAL 1", data.Settings.EInvoicing.Croatia!.FiscalCertificateName);
        Assert.NotNull(data.Settings.EInvoicing.Croatia.FiscalCertificateThumbprint);
    }

    private static (byte[] File, string Password) SelfSigned(string name)
    {
        using var key = System.Security.Cryptography.RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            $"CN={name}", key, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(2));
        const string password = "cert-pass";
        return (certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, password), password);
    }

    #endregion

    #region Test connection

    /// <summary>A country module that answers a connection test and keeps the context it was given.</summary>
    private sealed class RecordingModule(EInvoiceCountry country, EInvoiceConnectionResult answer) : IEInvoiceCountryModule
    {
        public EInvoiceCountry Country => country;
        public EInvoiceRouteContext? Context { get; private set; }

        public void Prepare(CompanyData data, EInvoiceDocument document) { }
        public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.UblPeppol;
        public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => [];
        public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) => throw new NotSupportedException();

        public IEInvoiceRoute CreateRoute(EInvoiceRouteContext context)
        {
            Context = context;
            return new AnsweringRoute(answer, context);
        }
    }

    private sealed class AnsweringRoute(EInvoiceConnectionResult answer, EInvoiceRouteContext context) : IEInvoiceRoute
    {
        public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
        {
            if (answer.Ok && context.Settings is PolandEInvoiceSettings poland)
                poland.CertificateThumbprint = "WRITTEN-BY-THE-ROUTE";
            return Task.FromResult(answer);
        }

        public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task TestConnectionGoesThroughTheModuleWithTheUnsavedDetails()
    {
        using var scope = new EInvoicingScope();
        scope.Use(EInvoiceCountry.Poland);
        var until = new DateTime(2027, 12, 1);
        var module = new RecordingModule(EInvoiceCountry.Poland,
            new EInvoiceConnectionResult { Ok = true, Summary = "Connected", Environment = EInvoiceEnvironment.Test, ValidUntil = until });
        EInvoiceModules.Override(EInvoiceCountry.Poland, module);
        var data = CompanyIn("Poland");
        var vm = Loaded(data);

        vm.KsefToken = Token;
        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.NotNull(module.Context);
        Assert.NotSame(data, module.Context.Company);
        Assert.Equal(Token, module.Context.Credentials.KsefToken);
        Assert.Null(data.Settings.EInvoicing);

        Assert.True(vm.ConnectionOk);
        Assert.Equal(EInvoicingStatus.TestEnvironment, vm.Status);
        Assert.True(vm.ShowSwitchEnvironment);
        Assert.NotNull(vm.TokenValidText);
        Assert.NotNull(vm.StartDate);

        vm.Save();
        var saved = data.Settings.EInvoicing!.Poland!;
        Assert.True(saved.Enabled);
        Assert.Equal(until, saved.TokenValidUntil);
        Assert.Equal("WRITTEN-BY-THE-ROUTE", saved.CertificateThumbprint);
        Assert.Equal(Token, data.Settings.EInvoicing.Credentials.KsefToken);
    }

    [Fact]
    public async Task AFailedTestLeavesSendingOffAndSaysWhy()
    {
        using var scope = new EInvoicingScope();
        scope.Use(EInvoiceCountry.Hungary);
        EInvoiceModules.Override(EInvoiceCountry.Hungary,
            new RecordingModule(EInvoiceCountry.Hungary, new EInvoiceConnectionResult { Ok = false, Summary = "NAV didn't accept the login." }));
        var vm = Loaded(CompanyIn("Hungary"));

        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(vm.ConnectionOk);
        Assert.Equal("NAV didn't accept the login.", vm.ConnectionMessage);
        Assert.Equal(EInvoicingStatus.NotConnected, vm.Status);
        Assert.False(vm.HasChanges);
    }

    [Fact]
    public async Task Croatia_AsksForTheFiscalCertificateBeforeConnecting()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);
        var vm = Loaded(CompanyIn("Croatia"));
        vm.IsLiveRoute = true;

        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(vm.ConnectionOk);
        Assert.Equal(Core.EInvoicing.Croatian.CroatiaModule.FiscalCertificateMissing, vm.ConnectionMessage);
    }

    [Fact]
    public async Task Slovakia_AsksForTheB2BrouterKeyBeforeConnecting()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Slovakia, true);
        var vm = Loaded(CompanyIn("Slovakia"));
        vm.IsLiveRoute = true;

        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(vm.ConnectionOk);
        Assert.Equal(Core.EInvoicing.Slovak.B2BrouterMessages.KeyMissing, vm.ConnectionMessage);
    }

    [Theory]
    [InlineData(EInvoiceCountry.Greece, "Greece", "Invopop")]
    public async Task ACountryWithNoModuleYetSaysThereIsNoRoute(EInvoiceCountry country, string name, string service)
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(country, true);
        var vm = Loaded(CompanyIn(name));
        vm.IsLiveRoute = true;

        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(vm.ConnectionOk);
        Assert.Equal($"Argo Books can't connect to {service} yet.", vm.ConnectionMessage);
        Assert.Equal(EInvoicingStatus.NotConnected, vm.Status);
    }

    [Fact]
    public async Task RomaniaSendingWithACertificateAsksForOneUntilItIsChosen()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Romania, true);
        EInvoicingRelease.RomaniaCertificate = true;
        var supported = EInvoicingSettingsViewModel.CertificatesSupported;
        EInvoicingSettingsViewModel.CertificatesSupported = () => true;
        EInvoiceModules.Override(EInvoiceCountry.Romania, new RomaniaModule(new FakeCertificates(RomaniaTestKit.Certificate())));
        try
        {
            var vm = Loaded(CompanyIn("Romania", "RO12345678"));
            vm.IsLiveRoute = true;

            await vm.TestConnectionCommand.ExecuteAsync(null);

            Assert.False(vm.ConnectionOk);
            Assert.Equal(AnafRoute.NoCertificate, vm.ConnectionMessage);
            Assert.Equal(EInvoicingStatus.NotConnected, vm.Status);
        }
        finally
        {
            EInvoiceModules.Override(EInvoiceCountry.Romania, null);
            EInvoicingSettingsViewModel.CertificatesSupported = supported;
            EInvoicingRelease.RomaniaCertificate = false;
        }
    }

    [Fact]
    public async Task ConnectingAsksForAFilePasswordFirstAndCarriesOnOnceThereIsOne()
    {
        using var scope = new EInvoicingScope();
        scope.Use(EInvoiceCountry.Slovakia);
        var module = new RecordingModule(EInvoiceCountry.Slovakia,
            new EInvoiceConnectionResult { Ok = true, Summary = "Connected", Environment = EInvoiceEnvironment.Test, PlanName = "Basic" });
        EInvoiceModules.Override(EInvoiceCountry.Slovakia, module);
        var vm = Loaded(CompanyIn("Slovakia"), fileHasPassword: false);
        var asked = 0;
        vm.PasswordNeeded += () => asked++;

        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(1, asked);
        Assert.Null(module.Context);

        vm.PasswordChanged(true);
        await Task.Delay(50);

        Assert.NotNull(module.Context);
        Assert.Equal(EInvoicingStatus.TestEnvironment, vm.Status);
        Assert.Contains("Basic", vm.StatusDetail);
    }

    [Fact]
    public async Task SwitchingToProductionStopsSendingUntilTheNextTestPasses()
    {
        using var scope = new EInvoicingScope();
        scope.Use(EInvoiceCountry.Croatia);
        EInvoiceModules.Override(EInvoiceCountry.Croatia,
            new RecordingModule(EInvoiceCountry.Croatia, new EInvoiceConnectionResult { Ok = true, Summary = "Connected", Environment = EInvoiceEnvironment.Test }));
        var data = CompanyIn("Croatia", "72315083424");
        var vm = Loaded(data);
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Equal(EInvoicingStatus.TestEnvironment, vm.Status);

        vm.SwitchEnvironmentCommand.Execute(null);

        Assert.Equal(EInvoicingStatus.NotConnected, vm.Status);
        vm.Save();
        Assert.Equal(EInvoiceEnvironment.Production, data.Settings.EInvoicing!.Croatia!.Environment);
        Assert.False(data.Settings.EInvoicing.Croatia.Enabled);
    }

    #endregion

    #region File routes

    [Fact]
    public void ItalySavesFilesUntilPecSendingIsSwitchedOn()
    {
        var data = CompanyIn("Italy");
        var vm = Loaded(data);

        Assert.False(vm.HasRouteChoice);
        Assert.False(vm.ShowConnection);
        Assert.Equal(EInvoicingStatus.FileRouteOff, vm.Status);

        vm.TurnOnCommand.Execute(null);
        Assert.Equal(EInvoicingStatus.FileRoute, vm.Status);
        vm.Save();

        Assert.True(data.Settings.EInvoicing!.Italy!.Enabled);
        Assert.Equal(EInvoiceRouteChoice.FileExport, data.Settings.EInvoicing.Italy.Route);
        Assert.Equal(DateTime.Today, data.Settings.EInvoicing.Italy.StartDate);
    }

    [Fact]
    public void ChoosingToSendFromAPecMailboxNeedsAConnectionTest()
    {
        var italyPec = EInvoicingRelease.ItalyPec;
        EInvoicingRelease.ItalyPec = true;
        try
        {
            var data = CompanyIn("Italy");
            data.Settings.EInvoicing = new EInvoicingSettings { Italy = new ItalyEInvoiceSettings { Enabled = true } };
            var vm = Loaded(data);
            Assert.True(vm.HasRouteChoice);
            Assert.True(vm.IsFileRoute);

            vm.IsLiveRoute = true;

            Assert.True(vm.ShowConnection);
            Assert.Equal(EInvoicingStatus.NotConnected, vm.Status);
            Assert.True(vm.ShowSectionTestConnection);
        }
        finally
        {
            EInvoicingRelease.ItalyPec = italyPec;
        }
    }

    [Fact]
    public void TheGermanMailboxIsPremium()
    {
        var opened = new List<string>();
        var vm = new EInvoicingSettingsViewModel { OpenUpgrade = opened.Add };
        vm.Load(CompanyIn("Germany"), fileHasPassword: true, hasPremium: false);

        vm.WatchMailbox = true;

        Assert.False(vm.WatchMailbox);
        Assert.Equal([EInvoicingAccess.UpgradeSource], opened);
    }

    #endregion

    #region Document numbers

    [Fact]
    public void AnEInvoicingCompanyCanKeepCorrectiveInvoicesInTheirOwnSeries()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Poland, true);
        var data = CompanyIn("Poland");
        var vm = Loaded(data);

        Assert.Equal("FV/{YYYY}/{0000}", vm.InvoicePattern);
        Assert.Contains($"FV/{DateTime.Today.Year}/0001", vm.InvoicePreview);
        Assert.False(vm.OwnCorrectiveSeries);

        vm.InvoicePattern = "F/{YYYY}/{000}";
        vm.OwnCorrectiveSeries = true;
        vm.CorrectivePattern = "KOR/{YYYY}/{000}";
        Assert.Null(vm.SaveProblem);
        vm.Save();

        var numbering = new DocumentNumbering(data, EInvoiceCountry.Poland);
        Assert.Equal("F/{YYYY}/{000}", numbering.PatternOf(DocumentKind.Invoice));
        Assert.Equal("KOR/{YYYY}/{000}", numbering.PatternOf(DocumentKind.CorrectiveInvoice));
        Assert.Equal(DocumentKind.CorrectiveInvoice, numbering.StoredKind(DocumentKind.CreditNote));

        Assert.False(vm.CanChangeOwnSeries);
        vm.OwnCorrectiveSeries = false;
        Assert.True(vm.OwnCorrectiveSeries);
    }

    [Theory]
    [InlineData(EInvoiceCountry.Poland, "Poland", "FV/{0000}")]
    [InlineData(EInvoiceCountry.Poland, "Poland", "FV/{YYYY}")]
    [InlineData(EInvoiceCountry.Croatia, "Croatia", "{0}/{YYYY}")]
    public void APatternTheSeriesCantUseStopsTheSave(EInvoiceCountry country, string name, string pattern)
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(country, true);
        var vm = Loaded(CompanyIn(name));

        vm.InvoicePattern = pattern;

        Assert.NotNull(vm.NumberingProblem);
        Assert.NotNull(vm.SaveProblem);
    }

    [Fact]
    public void CroatianNumbersShowThePremisesAndDevice()
    {
        using var scope = new EInvoicingScope();
        EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);
        var vm = Loaded(CompanyIn("Croatia", "72315083424"));

        vm.PremisesMark = "ZG1";
        vm.DeviceMark = "1";

        Assert.Equal("{0}/{PREMISES}/{DEVICE}", vm.InvoicePattern);
        Assert.Contains("1/ZG1/1", vm.InvoicePreview);
    }

    #endregion

    [Theory]
    [InlineData("38429170652", true)]
    [InlineData("72315083424", true)]
    [InlineData("72315083425", false)]
    [InlineData("1234567890", false)]
    public void AnOperatorNeedsAValidOib(string oib, bool valid) =>
        Assert.Equal(valid, EInvoicingSettingsViewModel.IsValidOib(oib));
}

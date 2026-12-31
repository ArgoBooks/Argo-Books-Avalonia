using System.Text.Json;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Accountants;
using ArgoBooks.Core.Services.DueDates;
using Xunit;

namespace ArgoBooks.Tests.Services.Accountants;

/// <summary>The accountant's client list: rows kept up to date from files and from the website, what needs attention, and where it is kept.</summary>
public class AccountantClientListTests
{
    private static readonly DateTime Today = new(2027, 1, 15);
    private static readonly DateTime Now = new(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "clients");

    private static ClientFileFacts Facts(string name, string? id = null, DateTime? changed = null, ClientDue? due = null) =>
        new(id, Path.Combine(Folder, name + ".argo"), name, "Tom", due, changed ?? Now.AddDays(-1));

    [Fact]
    public void AddingAKeptFile_AddsItOnce_AndKeepsItOnThisComputer()
    {
        var state = new AccountantState();

        AccountantClientList.AddKeptFile(state, Facts("Harbour Cafe", "cafe"), Now);
        var row = AccountantClientList.AddKeptFile(state, Facts("Harbour Cafe Ltd", "cafe"), Now);

        Assert.Single(state.Clients);
        Assert.Equal("Harbour Cafe Ltd", row.Name);
        Assert.Equal(ClientBooksKeeper.Accountant, row.KeptBy);
        Assert.Equal(ClientBooksHolder.OnThisComputer, row.Holder);
        Assert.Equal(CompanyIdentity.Hash("cafe"), row.CompanyHash);
    }

    [Fact]
    public void AClientWhoOnlyInvited_IsFoundByTheHashOfTheirCompanyId()
    {
        var state = new AccountantState();
        var invited = new AccountantClient { CompanyHash = CompanyIdentity.Hash("cafe"), Holder = ClientBooksHolder.Invited };
        state.Clients.Add(invited);

        Assert.Same(invited, AccountantClientList.Find(state, "cafe", null));
        Assert.Null(AccountantClientList.Find(state, "bakery", null));
    }

    [Fact]
    public void OpeningAFileThatIsNotAClients_ChangesNothing()
    {
        var state = new AccountantState();

        Assert.Null(AccountantClientList.RefreshFromFile(state, Facts("Somebody Else", "else"), Now));
        Assert.Empty(state.Clients);
    }

    [Fact]
    public void OpeningAClientsFile_BringsTheNextDueAcross()
    {
        var state = new AccountantState();
        AccountantClientList.AddKeptFile(state, Facts("Harbour Cafe", "cafe"), Now);
        var due = new ClientDue(new DateTime(2027, 1, 31), new DueText("Sales tax return"), DueText.Name("Q4 2026"));

        var row = AccountantClientList.RefreshFromFile(state, Facts("Harbour Cafe", "cafe", due: due), Now)!;

        Assert.Equal(new DateTime(2027, 1, 31), row.NextDue);
        Assert.Equal("Sales tax return", row.NextDueWhat!.Text);
        Assert.Equal("Q4 2026", Assert.Single(row.NextDueFor!.Args!).Text);
    }

    [Fact]
    public void AFileWrittenAfterTheAccountantsSave_WasChangedByTheClient()
    {
        var state = new AccountantState();
        var row = AccountantClientList.AddKeptFile(state, Facts("Harbour Cafe", "cafe"), Now);
        AccountantClientList.RecordChangeByYou(row, Now);

        AccountantClientList.RefreshFromFile(state, Facts("Harbour Cafe", "cafe", changed: Now.AddSeconds(2)), Now);
        Assert.True(row.LastChangeByYou);

        AccountantClientList.RefreshFromFile(state, Facts("Harbour Cafe", "cafe", changed: Now.AddHours(3)), Now);
        Assert.False(row.LastChangeByYou);
        Assert.Equal(Now.AddHours(3), row.LastChange);
    }

    [Fact]
    public void Website_AddsAClientWhoInvitedTheAccountant()
    {
        var state = new AccountantState();

        AccountantClientList.ApplyServerStatus(state,
            [new ClientServerStatus { CompanyHash = "h1", CompanyName = "Harbour Cafe", OwnerName = "Tom", InvitedAt = Today.AddDays(-3) }], Now);

        var row = Assert.Single(state.Clients);
        Assert.Equal(ClientBooksHolder.Invited, row.Holder);
        Assert.Equal(ClientBooksKeeper.Client, row.KeptBy);
        Assert.Equal("Tom", row.Owner);
        Assert.Equal(Today.AddDays(-3), row.HolderSince);
    }

    [Fact]
    public void Website_SaysWhoHasTheBooks_FromTheNewestCopyAndChanges()
    {
        var state = new AccountantState();
        var copySent = Today.AddDays(-10);
        ClientServerStatus Status(DateTime? changesSent = null, DateTime? accepted = null) => new()
        {
            CompanyHash = "h1", CompanyName = "Harbour Cafe", CopySentAt = copySent, CopyId = "copy-1",
            CopyDividingDate = new DateTime(2026, 12, 31), ChangesSentAt = changesSent, ChangesAcceptedAt = accepted, AcceptedBy = "Tom"
        };

        AccountantClientList.ApplyServerStatus(state, [Status()], Now);
        var row = state.Clients[0];
        Assert.Equal(ClientBooksHolder.WithYou, row.Holder);
        Assert.Equal("copy-1", row.CopyId);
        Assert.Equal(new DateTime(2026, 12, 31), row.DividingDate);

        AccountantClientList.ApplyServerStatus(state, [Status(changesSent: Today.AddDays(-2))], Now);
        Assert.Equal(ClientBooksHolder.WaitingForClient, row.Holder);

        AccountantClientList.ApplyServerStatus(state, [Status(changesSent: Today.AddDays(-2), accepted: Today.AddDays(-1))], Now);
        Assert.Equal(ClientBooksHolder.WithClient, row.Holder);
        Assert.Equal("Tom", row.LastChangeBy);
        Assert.False(row.LastChangeByYou);
    }

    [Fact]
    public void Website_GivesAKeptFileItsPlan_ButNeverMovesItsBooks()
    {
        var state = new AccountantState();
        var row = AccountantClientList.AddKeptFile(state, Facts("Harbour Cafe", "cafe"), Now);

        AccountantClientList.ApplyServerStatus(state,
            [new ClientServerStatus { CompanyHash = row.CompanyHash!, CopySentAt = Today, Plan = "premium", PlanValidUntil = Now.AddDays(30) }], Now);

        Assert.Equal(ClientBooksHolder.OnThisComputer, row.Holder);
        Assert.Equal("premium", row.Plan);
        Assert.True(AccountantClientList.IsPremium(row, Now));
        Assert.False(AccountantClientList.IsPremium(row, Now.AddDays(31)));
    }

    [Theory]
    [InlineData(-2, DueTone.Soon)]
    [InlineData(7, DueTone.Soon)]
    [InlineData(8, DueTone.Near)]
    [InlineData(14, DueTone.Near)]
    [InlineData(15, DueTone.Normal)]
    public void DueDates_TurnAmberWithin14Days_AndRedWithin7(int days, DueTone expected)
    {
        Assert.Equal(expected, AccountantClientList.ToneOf(Today.AddDays(days), Today));
        Assert.Equal(DueTone.Normal, AccountantClientList.ToneOf(null, Today));
    }

    [Theory]
    [InlineData(ClientBooksHolder.WithYou, 8, true)]
    [InlineData(ClientBooksHolder.WithYou, 7, false)]
    [InlineData(ClientBooksHolder.WaitingForClient, 8, true)]
    [InlineData(ClientBooksHolder.WithClient, 30, false)]
    [InlineData(ClientBooksHolder.OnThisComputer, 30, false)]
    public void BooksHeldTooLong_NeedAttention(ClientBooksHolder holder, int daysHeld, bool expected)
    {
        var row = new AccountantClient { Holder = holder, HolderSince = Today.AddDays(-daysHeld) };

        Assert.Equal(expected, AccountantClientList.NeedsAttention(row, Today));
    }

    [Fact]
    public void ADueDateWithin14Days_NeedsAttention()
    {
        Assert.True(AccountantClientList.NeedsAttention(new AccountantClient { NextDue = Today.AddDays(14) }, Today));
        Assert.False(AccountantClientList.NeedsAttention(new AccountantClient { NextDue = Today.AddDays(15) }, Today));
    }

    [Fact]
    public void Counts_AndOrder_FollowTheClientList()
    {
        var state = new AccountantState
        {
            Clients =
            [
                new AccountantClient { Name = "Bakery", Holder = ClientBooksHolder.WithYou, NextDue = Today.AddDays(30) },
                new AccountantClient { Name = "Cafe", Holder = ClientBooksHolder.WaitingForClient, NextDue = Today.AddDays(3), Plan = "premium" },
                new AccountantClient { Name = "Arcade", Holder = ClientBooksHolder.Invited },
                new AccountantClient { Name = "Deli", Holder = ClientBooksHolder.OnThisComputer, NextDue = Today.AddDays(30) }
            ]
        };

        Assert.Equal(new ClientListCounts(WithYou: 1, WaitingForClients: 1, DueSoon: 1, OnPremium: 1, Total: 4),
            AccountantClientList.Counts(state, Today, Now));
        Assert.Equal(["Cafe", "Bakery", "Deli", "Arcade"], AccountantClientList.Ordered(state.Clients).Select(c => c.Name));
        Assert.Equal(["Cafe"], state.Clients.Where(c => AccountantClientList.Matches(c, ClientListFilter.NeedsAttention, Today)).Select(c => c.Name));
    }

    [Fact]
    public async Task Store_KeepsTheList_EncryptedForThisComputerOnly()
    {
        var path = Path.Combine(TestTempFolder.New("accountant-store-"), AccountantStore.FileName);
        var store = new AccountantStore(new EncryptionService(), () => "this-computer", path);
        var state = new AccountantState { Standing = AccountantStanding.Verified, PracticeCompanyId = "practice", OpenClientListAtStart = false };
        state.Clients.Add(new AccountantClient { Name = "Harbour Cafe", Holder = ClientBooksHolder.WithYou, NextDue = Today });

        await store.SaveAsync(state);

        var loaded = store.Load();
        Assert.Equal(AccountantStanding.Verified, loaded.Standing);
        Assert.Equal("practice", loaded.PracticeCompanyId);
        Assert.False(loaded.OpenClientListAtStart);
        Assert.Equal("Harbour Cafe", Assert.Single(loaded.Clients).Name);
        Assert.DoesNotContain("Harbour Cafe", await File.ReadAllTextAsync(path));

        Assert.Empty(new AccountantStore(new EncryptionService(), () => "another-computer", path).Load().Clients);
    }

    [Fact]
    public void Store_WithNoFile_StartsEmpty_AndOpensTheClientListAtStart()
    {
        var path = Path.Combine(TestTempFolder.New("accountant-store-"), AccountantStore.FileName);

        var state = new AccountantStore(new EncryptionService(), () => "this-computer", path).Load();

        Assert.Empty(state.Clients);
        Assert.True(state.OpenClientListAtStart);
        Assert.Equal(AccountantStanding.Pending, state.Standing);
    }

    [Fact]
    public void ServerAnswers_ReadTheClientsStatus()
    {
        using var json = JsonDocument.Parse("""
            {"success":true,"clients":[
              {"company_hash":"h1","company_name":"Harbour Cafe","copy_sent_at":"2027-01-05T10:00:00Z","copy_id":"c1",
               "copy_dividing_date":"2026-12-31","plan":"premium","plan_valid_until":"2027-02-14"},
              {"company_name":"No hash, so not a client"}
            ]}
            """);

        var client = Assert.Single(AccountantServerClient.ReadClients(json.RootElement));
        Assert.Equal("h1", client.CompanyHash);
        Assert.Equal(new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc), client.CopySentAt);
        Assert.Equal(new DateTime(2026, 12, 31), client.CopyDividingDate!.Value.Date);
        Assert.Equal("premium", client.Plan);
    }

    [Fact]
    public void ServerAnswers_ReadTheAccountantsStanding_AndTheirCode()
    {
        using var status = JsonDocument.Parse("""
            {"success":true,"status":"verified","name":"Mei Lin Shah","firm":"Shah & Co","code":"SHAHCO","reward_mode":"give_to_clients",
             "clients_linked":6,"clients_on_premium":5,"referred_customers":4,"earned":"450.50","devices_used":2}
            """);
        using var code = JsonDocument.Parse("""{"success":true,"code":"SHAHCO","name":"Mei Lin Shah","firm":"Shah & Co","offer":"half_price_first_year"}""");

        var read = AccountantServerClient.ReadStatus(status.RootElement);
        Assert.Equal(AccountantStanding.Verified, read.Standing);
        Assert.Equal(AccountantRewardMode.GiveToClients, read.Profile.RewardMode);
        Assert.Equal(450.50m, read.Profile.Earned);
        Assert.Equal(2, read.Profile.ComputersInUse);

        Assert.Equal(new AccountantCodeResult("SHAHCO", "Mei Lin Shah", "Shah & Co", AccountantOffer.HalfPriceFirstYear),
            AccountantServerClient.ReadCode(code.RootElement));
        using var unknown = JsonDocument.Parse("""{"success":false}""");
        Assert.Null(AccountantServerClient.ReadCode(unknown.RootElement));

        using var withLink = JsonDocument.Parse("""{"success":true,"code":"shahco","name":"Mei Lin Shah","offer":"free_month","checkout_url":"https://argorobots.com/a/shahco?to=checkout&via=code"}""");
        Assert.Equal("https://argorobots.com/a/shahco?to=checkout&via=code", AccountantServerClient.ReadCode(withLink.RootElement)!.CheckoutUrl);
    }
}

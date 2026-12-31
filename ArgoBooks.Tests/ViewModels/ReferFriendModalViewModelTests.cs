using ArgoBooks.Controls;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Refer a friend window: the link and message to copy, the counts, the green panel for earned months and one row per friend.</summary>
public class ReferFriendModalViewModelTests
{
    private readonly List<string> _copied = [];
    private readonly List<string> _opened = [];
    private readonly List<ReferStatus> _applied = [];

    private ReferFriendModalViewModel Window(Func<CancellationToken, Task<ReferStatus?>> fetch, TimeSpan? copiedFor = null) =>
        new(fetch,
            status => { _applied.Add(status); return Task.CompletedTask; },
            text => { _copied.Add(text); return Task.FromResult(true); },
            url => { _opened.Add(url); return true; },
            copiedFor ?? TimeSpan.Zero);

    private static ReferStatus Sample() => ReferFriendService.Parse(ReferFriendServiceTests.SampleAnswer)!;

    [Fact]
    public async Task Open_ShowsTheLinkCountsAndFriends()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(Sample()));

        await vm.OpenAsync();

        Assert.True(vm.IsOpen);
        Assert.True(vm.IsLoaded);
        Assert.False(vm.IsLoading);
        Assert.False(vm.HasError);
        Assert.Equal("argorobots.com/f/k7q2mx", vm.Link);
        Assert.Equal("I do my books in Argo Books. This link gets you your first month of Premium free: argorobots.com/f/k7q2mx", vm.Message);
        Assert.Equal((5, 2, 2), (vm.Joined, vm.Paying, vm.MonthsEarned));
        Assert.True(vm.HasFriends);
        Assert.Equal(5, vm.Friends.Count);
        Assert.Equal("Joined 9 Jan 2027", vm.Friends[0].Title);
    }

    [Fact]
    public async Task Open_PassesTheAnswerOnSoFreeMonthsCanSwitchPremiumOn()
    {
        var status = Sample();
        var vm = Window(_ => Task.FromResult<ReferStatus?>(status));

        await vm.OpenAsync();

        Assert.Same(status, Assert.Single(_applied));
    }

    [Fact]
    public async Task Open_WebsiteUnreachable_ShowsTheErrorAndAppliesNothing()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null));

        await vm.OpenAsync();

        Assert.True(vm.HasError);
        Assert.False(vm.IsLoaded);
        Assert.False(vm.IsLoading);
        Assert.Empty(_applied);
    }

    [Fact]
    public async Task Retry_AfterAnError_LoadsTheLink()
    {
        var answers = new Queue<ReferStatus?>([null, Sample()]);
        var vm = Window(_ => Task.FromResult(answers.Dequeue()));

        await vm.OpenAsync();
        await vm.RetryCommand.ExecuteAsync(null);

        Assert.False(vm.HasError);
        Assert.True(vm.IsLoaded);
        Assert.Equal("argorobots.com/f/k7q2mx", vm.Link);
    }

    [Fact]
    public async Task Reopen_WebsiteUnreachable_KeepsTheLinkAlreadyShown()
    {
        var answers = new Queue<ReferStatus?>([Sample(), null]);
        var vm = Window(_ => Task.FromResult(answers.Dequeue()));

        await vm.OpenAsync();
        vm.CloseCommand.Execute(null);
        await vm.OpenAsync();

        Assert.False(vm.HasError);
        Assert.True(vm.IsLoaded);
        Assert.Equal("argorobots.com/f/k7q2mx", vm.Link);
    }

    [Fact]
    public void Close_ClosesTheWindow()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(Sample()));
        vm.IsOpen = true;

        vm.CloseCommand.Execute(null);

        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void Show_NoFriendsAndNoMonths_ShowsTheExplainer()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null));

        vm.Show(new ReferStatus { Success = true, Link = "argorobots.com/f/abc123", Months = new ReferMonths { State = "none" } });

        Assert.False(vm.HasFriends);
        Assert.False(vm.ShowPanel);
        Assert.True(vm.ShowExplainer);
    }

    [Fact]
    public void Show_MonthsMoved_ShowsTheGreenPanelInsteadOfTheExplainer()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null));

        vm.Show(Sample());

        Assert.True(vm.ShowPanel);
        Assert.False(vm.ShowExplainer);
        Assert.Equal("2 free months added to your plan", vm.PanelTitle);
        Assert.Equal("Your next payment moves from 20 Jan to 20 Mar 2027. Your plan and card stay the same.", vm.PanelText);
    }

    [Fact]
    public void Panel_OneMonthMoved()
    {
        var panel = ReferFriendModalViewModel.Panel(new ReferMonths { State = "moved", Count = 1, MovedFrom = "2027-01-20", MovedTo = "2027-02-20" });

        Assert.Equal("1 free month added to your plan", panel!.Value.Title);
        Assert.Equal("Your next payment moves from 20 Jan to 20 Feb 2027. Your plan and card stay the same.", panel.Value.Text);
    }

    [Fact]
    public void Panel_PremiumOn_OneMonth()
    {
        var panel = ReferFriendModalViewModel.Panel(new ReferMonths { State = "premium_on", Count = 1, PremiumUntil = "2027-02-28" });

        Assert.Equal("Premium is on until 28 Feb 2027", panel!.Value.Title);
        Assert.Equal("That's your free month. Then you go back to the Free plan, with nothing to cancel.", panel.Value.Text);
    }

    [Fact]
    public void Panel_PremiumOn_SeveralMonthsRunOneAfterTheOther()
    {
        var panel = ReferFriendModalViewModel.Panel(new ReferMonths { State = "premium_on", Count = 3, PremiumUntil = "2027-04-30" });

        Assert.Equal("Premium is on until 30 Apr 2027", panel!.Value.Title);
        Assert.Equal("That's your 3 free months, one after the other. Then you go back to the Free plan, with nothing to cancel.", panel.Value.Text);
    }

    [Theory]
    [InlineData(1, "1 free month waiting", "It starts when your current Premium ends.")]
    [InlineData(2, "2 free months waiting", "They start when your current Premium ends.")]
    public void Panel_Saved(int count, string title, string text)
    {
        var panel = ReferFriendModalViewModel.Panel(new ReferMonths { State = "saved", Count = count });

        Assert.Equal((title, text), panel!.Value);
    }

    [Fact]
    public void Panel_NoneOrMissingDates_IsNothing()
    {
        Assert.Null(ReferFriendModalViewModel.Panel(null));
        Assert.Null(ReferFriendModalViewModel.Panel(new ReferMonths { State = "none", Count = 2 }));
        Assert.Null(ReferFriendModalViewModel.Panel(new ReferMonths { State = "moved", Count = 1 }));
        Assert.Null(ReferFriendModalViewModel.Panel(new ReferMonths { State = "premium_on", Count = 1 }));
    }

    [Fact]
    public void Rows_SayHowFarEachFriendHasGot()
    {
        var rows = Sample().Friends.Select(ReferFriendRow.From).ToList();

        Assert.Equal(("Joined 9 Jan 2027", "On their free month until 8 Feb.", "Free month", BadgeVariant.Info),
            (rows[0].Title, rows[0].Detail, rows[0].Badge, rows[0].BadgeVariant));
        Assert.Equal(("Joined 2 Dec 2026", "Paying since 1 Jan. Your free month comes on 31 Jan.", "Paying", BadgeVariant.Success),
            (rows[1].Title, rows[1].Detail, rows[1].Badge, rows[1].BadgeVariant));
        Assert.Equal(("Joined 6 Nov 2026", "Paying since 6 Dec. Your free month came on 5 Jan.", "Month earned", BadgeVariant.Primary),
            (rows[2].Title, rows[2].Detail, rows[2].Badge, rows[2].BadgeVariant));
        Assert.Equal(("Joined 1 Oct 2026", "Their free month ended on 31 Oct.", "Not paying", BadgeVariant.Neutral),
            (rows[3].Title, rows[3].Detail, rows[3].Badge, rows[3].BadgeVariant));
        Assert.Equal(("Joined 1 Sep 2026", "Referring yourself doesn't earn a free month.", "No free month", BadgeVariant.Neutral),
            (rows[4].Title, rows[4].Detail, rows[4].Badge, rows[4].BadgeVariant));
    }

    [Fact]
    public async Task CopyLink_CopiesTheLinkAndSaysCopiedForAMoment()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null), TimeSpan.FromMilliseconds(200));
        vm.Show(Sample());
        Assert.Equal("Copy link", vm.CopyLinkText);

        var copying = vm.CopyLinkCommand.ExecuteAsync(null);

        Assert.Equal("argorobots.com/f/k7q2mx", Assert.Single(_copied));
        Assert.True(vm.LinkCopied);
        Assert.Equal("Copied", vm.CopyLinkText);
        await copying;
        Assert.False(vm.LinkCopied);
        Assert.Equal("Copy link", vm.CopyLinkText);
    }

    [Fact]
    public async Task CopyMessage_CopiesTheReadyMessage()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null), TimeSpan.FromMilliseconds(200));
        vm.Show(Sample());

        var copying = vm.CopyMessageCommand.ExecuteAsync(null);

        Assert.Equal(vm.Message, Assert.Single(_copied));
        Assert.True(vm.MessageCopied);
        Assert.Equal("Copied", vm.CopyMessageText);
        Assert.False(vm.LinkCopied);
        await copying;
        Assert.Equal("Copy message", vm.CopyMessageText);
    }

    [Fact]
    public async Task Copy_ClipboardRefuses_DoesNotSayCopied()
    {
        var vm = new ReferFriendModalViewModel(_ => Task.FromResult<ReferStatus?>(null), _ => Task.CompletedTask,
            _ => Task.FromResult(false), _ => true, TimeSpan.Zero);
        vm.Show(Sample());

        await vm.CopyLinkCommand.ExecuteAsync(null);

        Assert.False(vm.LinkCopied);
    }

    [Fact]
    public void OpenTerms_OpensTheTermsTheWebsiteNamed()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null));
        var status = Sample();
        status.TermsUrl = "https://argorobots.com/legal/referral-terms.php?v=2";
        vm.Show(status);

        vm.OpenTermsCommand.Execute(null);

        Assert.Equal("https://argorobots.com/legal/referral-terms.php?v=2", Assert.Single(_opened));
    }

    [Fact]
    public void OpenTerms_BeforeLoading_OpensTheTermsPage()
    {
        var vm = Window(_ => Task.FromResult<ReferStatus?>(null));

        vm.OpenTermsCommand.Execute(null);

        Assert.Equal("https://argorobots.com/legal/referral-terms.php", Assert.Single(_opened));
    }
}

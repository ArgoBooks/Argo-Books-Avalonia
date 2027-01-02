using System.Text.Json;
using ArgoBooks.Mobile.Tests.Features.Home;
using ArgoBooks.Mobile.Tests.UI;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Platform;

[Collection(PhoneUi.Name)]
[FreshPhoneUi]
public sealed class WidgetSummaryTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "argo-widget-" + Guid.NewGuid().ToString("N"));

    public WidgetSummaryTests() => HomeTestBooks.UseTestApp();

    public void Dispose()
    {
        DisplaySettings.Current.HideAmounts = false;
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void The_summary_words_what_customers_owe_and_this_months_money_in()
    {
        var summary = WidgetSummary.From(FakeBooksHub.FromSnapshot(HomeTestBooks.Make()).Current, hideAmounts: false);

        Assert.True(summary.Paired);
        Assert.Equal("Maple Bakery", summary.Company);
        Assert.Contains("900", summary.Owed);
        Assert.Equal("3 invoices, 2 overdue", summary.OwedNote);
        Assert.StartsWith("+", summary.MoneyIn);
        Assert.Equal("December", summary.MoneyInNote);
    }

    [Fact]
    public void The_widget_words_its_month_and_update_in_the_phones_language()
    {
        try
        {
            PhoneLanguage.Use("fr");
            var summary = WidgetSummary.From(FakeBooksHub.FromSnapshot(HomeTestBooks.Make()).Current, hideAmounts: false);

            Assert.Equal("d\u00e9cembre", summary.MoneyInNote);
            var updated = HeadText.WidgetUpdated(new DateTime(2025, 12, 3, 12, 0, 0, DateTimeKind.Utc), twentyFourHour: true);
            Assert.StartsWith("Mis \u00e0 jour ", updated);
            Assert.Contains("d\u00e9c.", updated);
        }
        finally
        {
            PhoneLanguage.Use("en");
        }
    }

    [Fact]
    public void Hidden_amounts_stay_hidden_on_the_home_screen()
    {
        var summary = WidgetSummary.From(FakeBooksHub.FromSnapshot(HomeTestBooks.Make()).Current, hideAmounts: true);

        Assert.Equal(Money.HiddenText, summary.Owed);
        Assert.Equal(Money.HiddenText, summary.MoneyIn);
    }

    [Fact]
    public async Task The_file_the_widgets_read_holds_only_the_worded_figures()
    {
        var hub = FakeBooksHub.FromSnapshot(HomeTestBooks.Make());
        await hub.InitializeAsync();
        var told = 0;
        var path = WidgetSummary.FilePath(_folder);

        new WidgetSummaryWriter(hub, path, () => told++).WriteNow();

        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(["Paired", "Company", "Owed", "OwedNote", "MoneyIn", "MoneyInNote", "UpdatedAtUtc"],
            json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, told);
        Assert.Equal("Maple Bakery", WidgetSummary.Read(_folder).Company);
    }

    [Fact]
    public void Nothing_is_written_before_the_engine_has_read_its_companies()
    {
        var path = WidgetSummary.FilePath(_folder);

        new WidgetSummaryWriter(FakeBooksHub.FromSnapshot(HomeTestBooks.Make()), path).WriteNow();

        Assert.False(File.Exists(path));
        Assert.Equal(WidgetSummary.NotPaired, WidgetSummary.Read(_folder));
    }
}

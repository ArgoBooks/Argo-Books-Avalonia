using ArgoBooks.Mobile.UI.Features.Capture.Reading;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Platform.Fakes;
using Xunit;

namespace ArgoBooks.Mobile.Tests.Features.Capture;

public class ReadCountTests
{
    [Fact]
    public async Task A_read_for_a_paired_company_carries_its_device_token()
    {
        var auth = (await DeviceApiAuth.CreateAsync(new FakeSecureStore())).ForCompany("phone-token");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.test/api/ai/completions.php");

        auth.AddAuthHeaders(request);

        Assert.Equal("phone-token", Assert.Single(request.Headers.GetValues("X-Sync-Device-Token")));
        Assert.Single(request.Headers.GetValues("X-Device-Id"));
    }

    [Theory]
    [InlineData("""{"success":true,"tier":"free","remaining":7,"monthly_limit":10}""", 7)]
    [InlineData("""{"success":true,"tier":"premium","remaining":480,"monthly_limit":500}""", null)]
    [InlineData("""{"success":false,"error":"Invalid or expired license key"}""", -1)]
    [InlineData("not json", -1)]
    public void The_servers_count_is_shown_for_the_free_plan_only(string json, int? expected)
    {
        var known = PhoneReadAllowance.ServerRemaining(json, out var remaining);

        Assert.Equal(expected != -1, known);
        if (known)
            Assert.Equal(expected, remaining);
    }
}

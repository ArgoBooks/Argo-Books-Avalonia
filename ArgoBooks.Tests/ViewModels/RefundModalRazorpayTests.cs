using System.Net;
using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>A refund of a payment made through Razorpay asks the portal to refund it through Razorpay.</summary>
public class RefundModalRazorpayTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            // A refusal ends the request step, so the test needs no code entry or countdown.
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{ "success": false, "error": "TEST_STOP" }""", Encoding.UTF8, "application/json")
            };
        }
    }

    [Fact]
    public async Task Refunding_a_Razorpay_payment_sends_provider_razorpay_and_its_payment_id()
    {
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-2026-001", OriginalCurrency = "INR",
            Subtotal = 1000m, TaxAmount = 180m, Total = 1180m,
            LineItems = { new LineItem { Description = "Saree", Quantity = 1, UnitPrice = 1000m } }
        };
        var payment = new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Amount = 1180m, OriginalCurrency = "INR",
            Source = PaymentSource.Online, PaymentMethod = PaymentMethod.Razorpay, ProviderPaymentId = "pay_29QQoUBi66xm2f"
        };
        var handler = new RecordingHandler();
        var vm = new RefundModalViewModel(new RefundService(new HttpClient(handler)), invoice, [payment], "Asha Verma");

        await vm.ContinueCommand.ExecuteAsync(null);

        Assert.NotNull(handler.Body);
        Assert.Contains("\"provider\":\"razorpay\"", handler.Body);
        Assert.Contains("\"provider_payment_id\":\"pay_29QQoUBi66xm2f\"", handler.Body);
        Assert.Contains("\"currency\":\"INR\"", handler.Body);
    }

    private sealed class ProcessingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "success": true, "state": "processing", "velocityTier": "normal" }""", Encoding.UTF8, "application/json")
            });
    }

    [Fact]
    public async Task A_refund_the_provider_finishes_later_ends_on_the_started_message()
    {
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-2026-001", OriginalCurrency = "INR",
            Subtotal = 1000m, TaxAmount = 180m, Total = 1180m,
            LineItems = { new LineItem { Description = "Saree", Quantity = 1, UnitPrice = 1000m } }
        };
        var payment = new Payment
        {
            Id = "PAY-1", InvoiceId = "INV-1", Amount = 1180m, OriginalCurrency = "INR",
            Source = PaymentSource.Online, PaymentMethod = PaymentMethod.Razorpay, ProviderPaymentId = "pay_29QQoUBi66xm2f"
        };
        var vm = new RefundModalViewModel(new RefundService(new HttpClient(new ProcessingHandler())), invoice, [payment], "Asha Verma");
        typeof(RefundModalViewModel).GetField("_requestId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(vm, 7L);
        vm.Code = "123456";

        await vm.SubmitCodeCommand.ExecuteAsync(null);

        Assert.True(vm.IsSuccessStep);
        Assert.Equal("The refund has started. Argo Books records it once the payment provider confirms it.", vm.TerminalMessage);
    }
}

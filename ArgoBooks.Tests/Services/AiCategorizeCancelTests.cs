using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Cancelling an import while its products are being categorized stops the import, so the
/// cancel has to reach the import instead of being taken for an AI failure.
/// </summary>
public class AiCategorizeCancelTests
{
    /// <summary>Cancels the import while the AI is answering, as the user's cancel button does.</summary>
    private sealed class CancelledMidCall(CancellationTokenSource cts) : IGeminiService
    {
        public bool IsConfigured => true;

        public Task<string?> SendChatAsync(string systemPrompt, string userPrompt, int maxTokens = 4000,
            double temperature = 0.1, CancellationToken cancellationToken = default,
            OperationKind operation = OperationKind.Completion, long? sizeFeature = null)
        {
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(null);
        }
    }

    [Fact]
    public async Task CancelWhileCategorizing_StopsWithoutMakingCategories()
    {
        var data = new CompanyData();
        data.Products.Add(new Product { Id = "PRD-1", Name = "Chair" });
        using var cts = new CancellationTokenSource();
        var service = new SpreadsheetImportService(geminiService: new CancelledMidCall(cts));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.AiCategorizeMissingProductsAsync(data, cts.Token));

        Assert.Empty(data.Categories);
        Assert.Null(data.Products[0].CategoryId);
    }
}

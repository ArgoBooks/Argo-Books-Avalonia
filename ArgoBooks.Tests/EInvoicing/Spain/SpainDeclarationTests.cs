using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>Spain can only be switched on once the owner has typed their own details into the VERI*FACTU declaration.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SpainDeclarationTests
{
    [Fact]
    public void SwitchingSpainOn_NeedsTheProducersNumberAddressAndSignature()
    {
        if (!SpainRelease.Ready)
            return;

        Assert.False(string.IsNullOrWhiteSpace(VerifactuDeclaration.ProducerIdNumber), "Type the CRA Business Number into VerifactuDeclaration.ProducerIdNumber.");
        Assert.False(string.IsNullOrWhiteSpace(VerifactuDeclaration.ProducerAddress), "Type the postal address into VerifactuDeclaration.ProducerAddress.");
        Assert.True(VerifactuDeclaration.SignedOn != null, "Type the signing date into VerifactuDeclaration.SignedOn.");
        Assert.False(string.IsNullOrWhiteSpace(VerifactuDeclaration.SignedPlace), "Type the signing place into VerifactuDeclaration.SignedPlace.");
        Assert.True(VerifactuDeclaration.IsComplete);
    }
}

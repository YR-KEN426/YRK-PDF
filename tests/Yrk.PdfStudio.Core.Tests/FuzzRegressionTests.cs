using System.Text;
using Yrk.PdfStudio.Core.Pdf;
using Yrk.PdfStudio.Core.Pdf.Cos;
using Yrk.PdfStudio.Core.Pdf.Signatures;

namespace Yrk.PdfStudio.Core.Tests;

/// <summary>Minimised inputs found by tools/Fuzz (step 4 of plan 1.2.6); each one used to escape with an unexpected exception.</summary>
public sealed class FuzzRegressionTests
{
    // "n g R" with a generation beyond Int32 used to throw OverflowException from int.Parse.
    private const string OversizedGeneration = "\n6 0 obj<</()/()/[0 2474836473 ";

    // A trailer pointing at a missing object: the file loads, but it has no catalog.
    private const string MissingCatalog = "trailer<</ 6/Root 1 0 R>>";

    [Fact]
    public void Oversized_reference_generation_is_not_a_reference_and_does_not_overflow()
    {
        var error = Record.Exception(() => CosDocument.Load(Encoding.Latin1.GetBytes(OversizedGeneration)));

        Assert.True(error is null or PdfException, error?.ToString());
    }

    [Fact]
    public void Verifier_reports_no_signatures_for_a_file_without_a_catalog()
    {
        var result = PdfSignatureVerifier.Verify(Encoding.Latin1.GetBytes(MissingCatalog), new PdfVerifyOptions(CheckRevocation: false));

        Assert.Empty(result);
    }

    [Fact]
    public void Verifier_does_not_throw_for_an_oversized_reference_generation()
    {
        var result = PdfSignatureVerifier.Verify(Encoding.Latin1.GetBytes(OversizedGeneration), new PdfVerifyOptions(CheckRevocation: false));

        Assert.Empty(result);
    }

    // A standard security handler with no /O entry: the owner-password route used to slice an empty array.
    private const string EncryptWithoutOwnerEntry = "trailer<</ 7/Encrypt 6 0 R/[<>]/Root 1>>6 0 obj<</Filter/Standard///[]/ 1>>";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("secret")]
    public void Encryption_dictionary_without_owner_entry_does_not_escape_with_an_argument_error(string? password)
    {
        var error = Record.Exception(() => CosDocument.Load(Encoding.Latin1.GetBytes(EncryptWithoutOwnerEntry), password));

        Assert.True(error is null or PdfException, error?.ToString());
    }
}

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;
using Xunit;

namespace NeuroLearn.Tests;

/// <summary>
/// Self-skips unless NEUROLEARN_TEST_TESSERACT/NEUROLEARN_TEST_PDFTOPPM point at real binaries - mirrors
/// PostgresFactAttribute's pattern exactly, so no contributor is required to have Tesseract/Poppler installed to
/// run the rest of the suite.
/// </summary>
public sealed class OcrFactAttribute : FactAttribute
{
    public OcrFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEUROLEARN_TEST_TESSERACT")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NEUROLEARN_TEST_PDFTOPPM")))
            Skip = "Set NEUROLEARN_TEST_TESSERACT and NEUROLEARN_TEST_PDFTOPPM to real tesseract/pdftoppm binary paths to run OCR tests.";
    }
}

/// <summary>
/// Exercises DocumentTextExtractor's OCR fallback against the real tesseract/pdftoppm binaries - never mocked,
/// since the whole point is proving the actual external-process pipeline (rasterize -> recognize -> reassemble by
/// page) works end to end. Test fixtures under TestAssets/ were generated once (ImageMagick + poppler's pdfunite)
/// from a real OCR'd sample image - see the PHASE4 notes for how.
/// </summary>
public sealed class DocumentOcrTests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "TestAssets", name);

    private static DocumentTextExtractor NewExtractor(bool enabled = true, int maxPages = 20, int timeoutSeconds = 240) =>
        new(Options.Create(new OcrOptions
        {
            Enabled = enabled,
            MaxPages = maxPages,
            TimeoutSeconds = timeoutSeconds,
            Language = "eng",
            TesseractBinary = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_TESSERACT") ?? "tesseract",
            PdftoppmBinary = Environment.GetEnvironmentVariable("NEUROLEARN_TEST_PDFTOPPM") ?? "pdftoppm",
        }), NullLogger<DocumentTextExtractor>.Instance);

    [OcrFact]
    public async Task ScannedPdfWithNoTextLayerIsRecognizedViaOcr()
    {
        await using var stream = File.OpenRead(Asset("ocr-sample-scanned.pdf"));
        var extractor = NewExtractor();

        var sections = await extractor.ExtractAsync(stream, "application/pdf", CancellationToken.None);

        var text = string.Concat(sections.Select(s => s.Text));
        Assert.Contains("derivative", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rate of change", text, StringComparison.OrdinalIgnoreCase);
    }

    [OcrFact]
    public async Task MixedDocumentPreservesPageOrderAcrossTextAndOcrSources()
    {
        await using var stream = File.OpenRead(Asset("mixed-document.pdf"));
        var extractor = NewExtractor();

        var sections = await extractor.ExtractAsync(stream, "application/pdf", CancellationToken.None);

        Assert.True(sections.Count >= 2, "Expected at least one section per page.");
        Assert.Contains("real text layer already", sections[0].Text, StringComparison.OrdinalIgnoreCase);
        var ocrSection = sections.FirstOrDefault(s => s.Text.Contains("derivative", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(ocrSection);
        // The real-text page's own section number must come before the OCR'd page's, proving page order survived
        // even though the two pages went through completely different extraction paths.
        Assert.True(sections[0].Number < ocrSection!.Number);
    }

    [OcrFact]
    public async Task ExceedingTheOcrPageCapFailsExplicitlyRatherThanAttemptingAnUnboundedJob()
    {
        await using var stream = File.OpenRead(Asset("too-many-scanned-pages.pdf"));
        var extractor = NewExtractor(maxPages: 20);

        var error = await Assert.ThrowsAsync<UnsupportedDocument>(() =>
            extractor.ExtractAsync(stream, "application/pdf", CancellationToken.None));

        Assert.Equal("ocr_page_limit", error.Code);
    }

    [OcrFact]
    public async Task DisablingOcrFailsAScannedDocumentExactlyAsBeforeThisFeatureExisted()
    {
        await using var stream = File.OpenRead(Asset("ocr-sample-scanned.pdf"));
        var extractor = NewExtractor(enabled: false);

        var error = await Assert.ThrowsAsync<UnsupportedDocument>(() =>
            extractor.ExtractAsync(stream, "application/pdf", CancellationToken.None));

        // Same code the pre-OCR codebase always threw for an image-only PDF - the kill switch must be a true
        // no-op regression to prior behavior, not a different failure mode.
        Assert.Equal("no_extractable_text", error.Code);
    }

    [Fact]
    public async Task NormalTextLayerPdfNeverInvokesOcrEvenWhenEnabled()
    {
        // No [OcrFact] needed - this must pass with no tesseract/pdftoppm involved at all, proving the fast path
        // for ordinary (non-scanned) PDFs is untouched by this feature. Deliberately points the binaries at
        // something that would fail loudly if ever invoked, so a regression here can't pass silently.
        await using var stream = File.OpenRead(Asset("text-page.pdf"));
        var extractor = new DocumentTextExtractor(Options.Create(new OcrOptions
        {
            Enabled = true, TesseractBinary = "this-binary-does-not-exist", PdftoppmBinary = "this-binary-does-not-exist",
        }), NullLogger<DocumentTextExtractor>.Instance);

        var sections = await extractor.ExtractAsync(stream, "application/pdf", CancellationToken.None);

        Assert.Contains("real text layer already", string.Concat(sections.Select(s => s.Text)), StringComparison.OrdinalIgnoreCase);
    }
}

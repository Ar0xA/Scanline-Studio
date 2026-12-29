using ScanlineStudio.Application;

namespace ScanlineStudio.Host.Tests;

public sealed class HelpContentPackagingTests
{
    [Theory]
    [InlineData("index.html")]
    [InlineData("de/index.html")]
    public void GuidedFskExamplesInPackagedHelpMatchTheReferenceCodec(string relativePath)
    {
        var index = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "help", relativePath));
        Assert.Contains("id=\"guided-qso\"", index, StringComparison.Ordinal);
        Assert.Contains("id=\"guided-fsk\"", index, StringComparison.Ordinal);
        const string a = "PA1ABC";
        const string b = "DL2XYZ";
        QsoCard[] turns =
        [
            new(QsoTurn.Cq, a, null),
            new(QsoTurn.Report, b, a, "574"),
            new(QsoTurn.ConfirmAndReport, a, b, "585", true, "574"),
            new(QsoTurn.ConfirmAndClose, b, a, null, true, "585"),
            new(QsoTurn.Final73, a, b),
        ];
        foreach (var turn in turns)
        {
            var packet = new GuidedFskPacket(0x23456, turn);
            Assert.Contains($"<code>{Convert.ToHexString(packet.Pack())}</code>", index, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OfflineUserGuide_IsPackagedWithAllRuntimeAssets()
    {
        var helpDirectory = Path.Combine(AppContext.BaseDirectory, "help");
        var expectedFiles = new[] { "index.html", "styles.css", "help-search.js", "help.js" };

        foreach (var fileName in expectedFiles)
        {
            Assert.True(
                File.Exists(Path.Combine(helpDirectory, fileName)),
                $"Packaged help asset is missing: help/{fileName}");
        }

        var index = File.ReadAllText(Path.Combine(helpDirectory, "index.html"));
        Assert.Contains("<title>Scanline Studio User Guide</title>", index, StringComparison.Ordinal);
        Assert.Contains("src=\"help-search.js\"", index, StringComparison.Ordinal);
        Assert.Contains("src=\"help.js\"", index, StringComparison.Ordinal);
        Assert.Contains("href=\"styles.css\"", index, StringComparison.Ordinal);
    }

    [Fact]
    public void FeedbackForms_ArePackagedWithSharedAssets()
    {
        var feedbackDirectory = Path.Combine(AppContext.BaseDirectory, "feedback");
        foreach (var fileName in new[] { "bug.html", "feedback.html", "form.css", "form.js" })
        {
            Assert.True(
                File.Exists(Path.Combine(feedbackDirectory, fileName)),
                $"Packaged feedback asset is missing: feedback/{fileName}");
        }
    }
}

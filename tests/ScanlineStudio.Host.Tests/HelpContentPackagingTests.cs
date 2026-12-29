using System.Globalization;
using System.Text.Json;
using ScanlineStudio.Application;

namespace ScanlineStudio.Host.Tests;

public sealed class HelpContentPackagingTests
{
    public static IEnumerable<object[]> PackagedGuides()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "assets", "locale");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "locales.json")));
        foreach (var item in manifest.RootElement.EnumerateArray())
        {
            var code = CultureInfo.GetCultureInfo(item.GetProperty("code").GetString()!).TwoLetterISOLanguageName;
            yield return [code == "en" ? "index.html" : $"{code}/index.html"];
        }
    }

    [Theory]
    [MemberData(nameof(PackagedGuides))]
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

    [Theory]
    [MemberData(nameof(PackagedGuides))]
    public void FeedbackForms_ArePackagedWithSharedAssets(string guide)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "feedback");
        var language = Path.GetDirectoryName(guide)!;
        foreach (var fileName in new[] { "bug.html", "feedback.html" })
        {
            var template = File.ReadAllText(Path.Combine(directory, language, fileName));
            Assert.Contains("{{FORM_STYLE}}", template, StringComparison.Ordinal);
            Assert.Contains("{{FORM_SCRIPT}}", template, StringComparison.Ordinal);
        }
        Assert.True(File.Exists(Path.Combine(directory, "form.css")));
        Assert.True(File.Exists(Path.Combine(directory, "form.js")));
    }
}

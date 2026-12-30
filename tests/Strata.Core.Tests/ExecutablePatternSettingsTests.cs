using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ExecutablePatternSettingsTests
{
    private static JsonObject Document()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        return JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    }

    private static PluginSettings Parse(JsonObject doc) =>
        PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));

    [Fact]
    public void ShippedPatternsPreserveFilenameEvidence()
    {
        var patterns = Parse(Document()).ExecutablePatterns;
        Assert.Matches(patterns.Utility, "setup.exe");
        Assert.Matches(patterns.Uninstaller, "UNINS001.EXE");
        Assert.Matches(patterns.BareUninstall, "uninstall2");
        Assert.Matches(patterns.Version, "v1.2.3");
        Assert.Matches(patterns.Shipping, "Game-Win64-Shipping.exe");
        Assert.Matches(patterns.Updater, "updater.exe");
        Assert.Matches(patterns.Auxiliary, "helper.exe");
        Assert.Matches(patterns.SourceMaintenance, "uninstall");
        Assert.DoesNotMatch(patterns.SourceMaintenance, "Player");
        Assert.DoesNotMatch(patterns.Uninstaller, "uninstallHelper.exe");
        Assert.True(patterns.Utility.Options.HasFlag(RegexOptions.NonBacktracking));
        Assert.Equal(TimeSpan.FromMilliseconds(100), patterns.Utility.MatchTimeout);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".*")]
    [InlineData("[")]
    [InlineData("(?=example)example")]
    [InlineData("(a)\\1")]
    public void RejectsInvalidPatterns(string pattern)
    {
        var doc = Document();
        doc["executablePatterns"]!["utility"] = pattern;
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void RejectsMissingAndOversizedPatterns()
    {
        var doc = Document();
        doc["executablePatterns"]!.AsObject().Remove("sourceMaintenance");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        doc = Document();
        doc["executablePatterns"]!["utility"] = new string('a', 257);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        doc = Document();
        doc.Remove("executablePatterns");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }
}

using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ProductFolderSuffixTests
{
    private static byte[] Defaults() => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static PluginSettings Extended(byte[] defaults) => PluginSettings.ParseWithAdditions(defaults,
        Utf8("""{"version":1,"recognition":{"productFolderSuffixes":["Bundle"]}}"""));

    [Fact]
    public void LiteralSuffixesAreLocalToSettingsAndRespectWordBoundaries()
    {
        var defaults = Defaults();
        var plain = PluginSettings.Parse(defaults);
        var extended = Extended(defaults);

        Assert.Equal("Editor", DiscoverySignals.ProductStem("Editor v1.2-Bundle", extended));
        Assert.Equal("Editor", DiscoverySignals.ProductStem("Editor v1.2-bUnDlE", extended));
        Assert.Equal("EditorBundle", DiscoverySignals.ProductStem("EditorBundle", extended));
        Assert.Equal("Bundle", DiscoverySignals.ProductStem("Bundle", extended));
        Assert.Equal("Editor", DiscoverySignals.ProductStem("Editor v1.2-portable", plain));
        Assert.Equal("Editor", DiscoverySignals.ProductStem("Editor v1.2-portable", extended));
        Assert.Equal("Editor v1.2-Bundle", DiscoverySignals.ProductStem("Editor v1.2-Bundle", plain));
    }

    [Fact]
    public void MissingFolderRulesAreRejectedAtStartup()
    {
        var doc = JsonNode.Parse(Defaults())!;
        doc["recognition"]!.AsObject().Remove("productFolderSuffixes");
        Assert.Throws<InvalidDataException>(() => PluginSettings.Parse(Utf8(doc.ToJsonString())));
        doc = JsonNode.Parse(Defaults())!;
        doc["executablePatterns"]!.AsObject().Remove("productVersionSuffix");
        Assert.Throws<InvalidDataException>(() => PluginSettings.Parse(Utf8(doc.ToJsonString())));
    }

    [Fact]
    public void CustomVersionSuffixOnlyAffectsTheEndOfTheFolderName()
    {
        var doc = JsonNode.Parse(Defaults())!;
        doc["executablePatterns"]!["productVersionSuffix"] = "-build[0-9]+";
        var settings = PluginSettings.Parse(Utf8(doc.ToJsonString()));
        Assert.Equal("Editor", DiscoverySignals.ProductStem("Editor-build17 portable", settings));
        Assert.Equal("Editor-build17 Lite", DiscoverySignals.ProductStem("Editor-build17 Lite", settings));
        Assert.Equal("Editor v1.2", DiscoverySignals.ProductStem("Editor v1.2", settings));
    }

    [Fact]
    public void SavedPeReasonsAndExplanationsUseTheSameFolderRule()
    {
        const string root = @"Q:\Fiction";
        const string folder = root + @"\Editor v1.2-Bundle";
        var epoch = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [root],
        [
            new(root, true, null, epoch, false),
            new(folder, true, null, epoch, false),
            new(folder + @"\Editor.exe", false, epoch, epoch, false)
                { Metadata = new(new("Editor", "Fiction Works", "Editor.exe", "1.2", null), null, null) }
        ], [], epoch);
        foreach (var custom in new[] { true, false })
        {
            var settings = custom ? Extended(Defaults()) : PluginSettings.Parse(Defaults());
            var observed = Assert.Single(IndexedRecognition.Build(index, new IndexedFileEvidenceLookup(index), settings),
                item => item.Path == folder);
            Assert.Equal(custom, observed.Reasons.Contains("PeProductMatchesFolder"));
            Assert.Equal(custom, Assert.Single(observed.Executables).Evidence.Any(s => s.Contains("product matches folder")));
            Assert.Null(observed.MainExecutable);
        }
    }

    [Fact]
    public void LaunchRankingUsesInjectedFolderSuffixes()
    {
        var defaults = Defaults();
        var plain = PluginSettings.Parse(defaults);
        var extended = Extended(defaults);
        // Fictional paths are values only and are never opened.
        const string folder = @"Q:\Fiction\Editor v1.2-Bundle";
        const string exe = folder + @"\Editor.exe";
        var entry = new DiscoveryEntry(folder, "Editor v1.2-Bundle", TypeEntity.Application,
            DiscoveryStatus.FolderRunnable, null, [], [], false)
        {
            Disposition = DiscoveryDisposition.Product,
            ExecutableHypotheses = [new(exe, ExecutableRole.PossibleProduct, "", [])]
        };
        var ranked = Assert.Single(LaunchRanking.Explain(entry, extended).Alternatives);
        var original = Assert.Single(LaunchRanking.Explain(entry, plain).Alternatives);
        Assert.True(ranked.Score > original.Score);
        Assert.Equal(exe, LaunchRanking.Explain(entry, extended).RecommendedTarget);
    }

    [Theory]
    [InlineData("../bad")]
    [InlineData("two words")]
    [InlineData("Bundle*")]
    public void RejectsNonLiteralSuffixes(string suffix)
    {
        var additions = System.Text.Json.JsonSerializer.Serialize(new
        {
            version = 1,
            recognition = new { productFolderSuffixes = new[] { suffix } }
        });
        Assert.Throws<InvalidDataException>(() => PluginSettings.ParseWithAdditions(Defaults(), Utf8(additions)));
    }
}

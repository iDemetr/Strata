using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PluginAdditionsTests
{
    private static byte[] Defaults() => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private const string Additions = """
        {
          "version": 1,
          "applicationRules": [{"id":"fiction-app","folder":"FictionApp","file":"*.svx","role":"Application"}],
          "artifactRules": [{"id":"fiction-art","folder":"FictionArt","file":"*.fax","kind":"Plugin"}],
          "profiles": [{"id":"FictionProfile","type":"Data","role":"Fiction","folderPattern":"^FictionData$","filePattern":"\\.fdata$"}],
          "recognition": {"binaryDirectories":["FictionBin"]},
          "launchRanking": {"launcherSuffixes":["FICTIONLAUNCH"]},
          "folders": {"cache":["FictionCache"]},
          "environment": {"temp":["FICTION_TEMP"]},
          "artifacts": {"packageExtensions":[".fpkg"],"nugetExtensions":[".fnu"],"pluginExtensions":[".fplug"]}
        }
        """;

    [Fact]
    public void AdditionsPreserveDefaultsAndStayLocalToTheRegistry()
    {
        var defaults = Defaults();
        var original = PluginSettings.Parse(defaults);
        var plain = ModuleRegistry.CreateBundledFromSettings(defaults);
        var extended = ModuleRegistry.CreateBundledFromSettings(defaults, Utf8(Additions));
        var settings = extended.Settings;

        Assert.All(original.Recognition.BinaryDirectories, n => Assert.Contains(n, settings.Recognition.BinaryDirectories.AsEnumerable()));
        Assert.Contains("FictionBin", settings.Recognition.BinaryDirectories.AsEnumerable());
        Assert.All(original.LaunchRanking.LauncherSuffixes, n => Assert.Contains(n, settings.LaunchRanking.LauncherSuffixes));
        Assert.Contains("FICTIONLAUNCH", settings.LaunchRanking.LauncherSuffixes);
        Assert.All(original.Folders.Cache, n => Assert.Contains(n, settings.Folders.Cache.AsEnumerable()));
        Assert.Contains("FictionCache", settings.Folders.Cache.AsEnumerable());
        Assert.All(original.Environment["temp"], n => Assert.Contains(n, settings.Environment["temp"]));
        Assert.Contains("FICTION_TEMP", settings.Environment["temp"]);
        Assert.All(original.Artifacts.PackageExtensions, n => Assert.Contains(n, settings.Artifacts.PackageExtensions.AsEnumerable()));
        Assert.All(original.Artifacts.NugetExtensions, n => Assert.Contains(n, settings.Artifacts.NugetExtensions.AsEnumerable()));
        Assert.All(original.Artifacts.PluginExtensions, n => Assert.Contains(n, settings.Artifacts.PluginExtensions.AsEnumerable()));
        Assert.Contains(".fpkg", settings.Artifacts.PackageExtensions.AsEnumerable());
        Assert.Contains(".fnu", settings.Artifacts.NugetExtensions.AsEnumerable());
        Assert.Contains(".fplug", settings.Artifacts.PluginExtensions.AsEnumerable());
        Assert.All(original.Profiles, p => Assert.Contains(p, settings.Profiles));
        Assert.All(original.ApplicationRules, p => Assert.Contains(p, settings.ApplicationRules));
        Assert.All(original.ArtifactRules, p => Assert.Contains(p, settings.ArtifactRules));
        Assert.Contains(settings.Profiles, p => p.Id == "FictionProfile");
        Assert.Contains(settings.ArtifactRules, p => p.Id == "fiction-art");
        Assert.DoesNotContain("FictionBin", plain.Settings.Recognition.BinaryDirectories.AsEnumerable());
        Assert.DoesNotContain("FictionBin", ModuleRegistry.CreateBundled().Settings.Recognition.BinaryDirectories.AsEnumerable());

        // Paths are values in an invented index and are never opened.
        const string root = @"Q:\Fiction";
        var folder = Path.Combine(root, "FictionApp");
        var epoch = DateTimeOffset.UnixEpoch;
        var index = new PathIndexDocument(1, [root], [new(root, true, null, epoch, false),
            new(folder, true, null, epoch, false), new(Path.Combine(folder, "one.svx"), false, epoch, epoch, false)], [], epoch);
        var evidence = extended.BuildIndexedCards(index).Cards.SelectMany(c => c.Instances)
            .SelectMany(i => i.Evidence).ToArray();
        Assert.Contains(evidence, e => e.Source == "Configured application rule: fiction-app" && !e.Confirmed);
        Assert.DoesNotContain(plain.BuildIndexedCards(index).Cards.SelectMany(c => c.Instances)
            .SelectMany(i => i.Evidence), e => e.Source == "Configured application rule: fiction-app");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"version\":2}")]
    [InlineData("{\"version\":1,\"version\":1}")]
    [InlineData("{\"version\":1,\"folders\":{\"cache\":[\"one\"],\"cache\":[\"two\"]}}")]
    [InlineData("{\"version\":1,\"unknown\":[]}")]
    [InlineData("{\"version\":1,\"folders\":{\"unknown\":[\"one\"]}}")]
    [InlineData("{\"version\":1,\"artifacts\":{\"packageFiles\":[\"one\"]}}")]
    [InlineData("{\"version\":1,\"scan\":{\"maxScanDepth\":1}}")]
    [InlineData("{\"version\":1,\"recognition\":{\"binaryDirectories\":[\"UI\"]}}")]
    [InlineData("{\"version\":1,\"launchRanking\":{\"launcherSuffixes\":[\"CLI\"]}}")]
    [InlineData("{\"version\":1,\"artifacts\":{\"pluginExtensions\":[\".NUPKG\"]}}")]
    [InlineData("{\"version\":1,\"folders\":{\"cache\":[null]}}")]
    [InlineData("{\"version\":1,\"legacyScanRoots\":[]}")]
    [InlineData("{\"version\":1,\"launchRanking\":{\"launcherSuffixes\":\"Hub\"}}")]
    [InlineData("{")]
    public void InvalidAdditionsAreRejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(Defaults(), Utf8(json)));
    }

    [Fact]
    public void InvalidBytesAndOversizedAdditionsAreRejected()
    {
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(Defaults(), [0xff]));
        var oversized = Utf8("{\"version\":1}" + new string(' ', 256 * 1024));
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(Defaults(), oversized));
    }

    [Fact]
    public void AdditionsCannotRepairInvalidDefaultsOrExceedEffectiveLimit()
    {
        var defaults = JsonNode.Parse(Defaults())!;
        defaults["recognition"]!["gameMarkers"] = new JsonArray();
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(
            Utf8(defaults.ToJsonString()), Utf8("""{"version":1,"recognition":{"gameMarkers":["Example.dll"]}}""")));

        var names = Enumerable.Range(0, 170).Select(i => new string('Ж', 120) + i).ToArray();
        var additions = Utf8("""{"version":1,"folders":{"cache":LIST,"support":LIST,"artifact":LIST}}"""
            .Replace("LIST", "[\"" + string.Join("\",\"", names) + "\"]"));
        Assert.True(additions.Length < 256 * 1024);
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(Defaults(), additions));
    }

    [Fact]
    public void ExistingIdsAndNamesCannotBeAppendedAgain()
    {
        var defaults = Defaults();
        var doc = JsonNode.Parse(defaults)!;
        foreach (var key in new[] { "profiles", "applicationRules", "artifactRules" })
        {
            var items = doc[key]!.AsArray();
            if (items.Count == 0) continue;
            var addition = new JsonObject { ["version"] = 1, [key] = new JsonArray(items[0]!.DeepClone()) };
            Assert.Throws<InvalidDataException>(() =>
                ModuleRegistry.CreateBundledFromSettings(defaults, Utf8(addition.ToJsonString())));
        }
        var duplicate = """{"version":1,"folders":{"cache":["CACHE"]}}""";
        Assert.Throws<InvalidDataException>(() => ModuleRegistry.CreateBundledFromSettings(defaults, Utf8(duplicate)));
    }
}

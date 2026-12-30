using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Configuration;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedAddonTests
{
    private const string Root = @"Q:\Fiction";
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;

    private static JsonObject ShippedDocument() => JsonNode.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json")))!.AsObject();

    private static PluginSettings Parse(JsonObject doc) =>
        PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));

    private static IndexEntry Dir(string relative, bool stale = false) =>
        new(Path.Combine(Root, relative), true, null, Epoch, stale);

    private static IndexEntry FileEntry(string relative, bool stale = false) =>
        new(Path.Combine(Root, relative), false, Epoch, Epoch, stale);

    private static PathIndexDocument Index(IndexEntry[] entries, IndexIssue[]? issues = null) =>
        new(1, [Root], entries.OrderByDescending(e => e.Path, StringComparer.Ordinal).ToArray(),
            issues ?? [], Epoch);

    private static Dictionary<string, IndexedCardInstance> Artifacts(PathIndexDocument index,
        PluginSettings settings, ModuleRegistry? modules = null) =>
        IndexedCards.Build(index, settings: settings, modules: modules).Cards
            .Where(c => c.Kind == "Artifact").SelectMany(c => c.Instances)
            .ToDictionary(i => i.Path, StringComparer.OrdinalIgnoreCase);

    private static void AssertHint(Dictionary<string, IndexedCardInstance> artifacts, string relative,
        string state = "FilenameHint", params string[] filenames)
    {
        var instance = artifacts[Path.Combine(Root, relative)];
        Assert.Equal(state, instance.State);
        Assert.Null(instance.MainExecutable);
        Assert.Null(instance.CatalogId);
        Assert.Null(instance.PassportId);
        Assert.Empty(instance.Executables);
        Assert.All(instance.Evidence, e => Assert.False(e.Confirmed));
        foreach (var filename in filenames)
            Assert.Contains(instance.Evidence, e => e.Detail.Contains(filename, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PluginBundlesRequireDirectPluginFolderContext()
    {
        var settings = Parse(ShippedDocument());
        var index = Index([
            Dir("pLuGiNs"), Dir(@"pLuGiNs\Synth.VST3"), FileEntry(@"pLuGiNs\Synth.VST3\module.dll"),
            FileEntry(@"pLuGiNs\Legacy.vst"), Dir(@"pLuGiNs\Old.vst3", true),
            Dir("Other"), Dir(@"Other\Loose.vst3"), FileEntry(@"Other\Loose.vst"),
            Dir(@"pLuGiNs\Nested"), Dir(@"pLuGiNs\Nested\Unrelated.vst3")
        ]);
        var artifacts = Artifacts(index, settings);
        AssertHint(artifacts, @"pLuGiNs\Synth.VST3");
        AssertHint(artifacts, @"pLuGiNs\Legacy.vst");
        AssertHint(artifacts, @"pLuGiNs\Old.vst3", "StaleOrIncomplete");
        Assert.DoesNotContain(Path.Combine(Root, @"Other\Loose.vst3"), artifacts.Keys);
        Assert.DoesNotContain(Path.Combine(Root, @"Other\Loose.vst"), artifacts.Keys);
        Assert.DoesNotContain(Path.Combine(Root, @"pLuGiNs\Nested\Unrelated.vst3"), artifacts.Keys);
        Assert.Equal(3, artifacts.Count);
    }

    [Fact]
    public void ExtensionRequiresCurrentDirectManifestAndSupportingFile()
    {
        var settings = Parse(ShippedDocument());
        var index = Index([
            Dir("Types"), FileEntry(@"Types\EXTENSION.VSIXMANIFEST"), FileEntry(@"Types\[content_types].XML"),
            Dir("Assembly"), FileEntry(@"Assembly\extension.vsixmanifest"), FileEntry(@"Assembly\Actual.DLL"),
            Dir("ManifestOnly"), FileEntry(@"ManifestOnly\extension.vsixmanifest"),
            Dir("SupportOnly"), FileEntry(@"SupportOnly\only.dll"),
            Dir("Nested"), FileEntry(@"Nested\extension.vsixmanifest"), Dir(@"Nested\Child"),
            FileEntry(@"Nested\Child\[Content_Types].xml"),
            Dir("DirectoryMarker"), Dir(@"DirectoryMarker\extension.vsixmanifest"),
            FileEntry(@"DirectoryMarker\[Content_Types].xml"),
            Dir("DirectorySupport"), FileEntry(@"DirectorySupport\extension.vsixmanifest"),
            Dir(@"DirectorySupport\[Content_Types].xml"), Dir(@"DirectorySupport\fake.dll"),
            Dir("StaleManifest"), FileEntry(@"StaleManifest\extension.vsixmanifest", true),
            FileEntry(@"StaleManifest\[Content_Types].xml"),
            Dir("StaleSupport"), FileEntry(@"StaleSupport\extension.vsixmanifest"),
            FileEntry(@"StaleSupport\actual.dll", true),
            Dir("Blocked", true), Dir(@"Blocked\Child"), FileEntry(@"Blocked\Child\extension.vsixmanifest"),
            FileEntry(@"Blocked\Child\actual.dll"),
            Dir("Issue"), FileEntry(@"Issue\extension.vsixmanifest"), FileEntry(@"Issue\actual.dll")
        ], [new(Path.Combine(Root, "Issue"), "fictional access failure")]);
        var artifacts = Artifacts(index, settings);
        AssertHint(artifacts, "Types", "FilenameHint", "EXTENSION.VSIXMANIFEST", "[content_types].XML");
        AssertHint(artifacts, "Assembly", "FilenameHint", "extension.vsixmanifest", "Actual.DLL");
        Assert.Equal(2, artifacts.Count);
        var reversed = index with { Entries = index.Entries.Reverse().ToArray() };
        Assert.Equal(artifacts.Keys.Order(), Artifacts(reversed, settings).Keys.Order());
    }

    [Fact]
    public void PackageAndExtensionAtSamePathRemainSeparateHypotheses()
    {
        var settings = Parse(ShippedDocument());
        var index = Index([
            Dir("Mixed"),
            FileEntry(@"Mixed\AppxManifest.xml"), FileEntry(@"Mixed\AppxBlockMap.xml"),
            FileEntry(@"Mixed\extension.vsixmanifest"), FileEntry(@"Mixed\[Content_Types].xml")
        ]);
        var modules = ModuleRegistry.CreateBundled(settings);
        var cards = IndexedCards.Build(index, settings: settings, modules: modules).Cards;
        var artifact = Assert.Single(cards, c => c.Kind == "Artifact");
        var package = Assert.Single(cards, c => c.Kind == "Unresolved" &&
            c.Instances.Any(i => i.Evidence.Any(e => e.Detail == "PackageManifestSet")));
        var artifactInstance = Assert.Single(artifact.Instances);
        var packageInstance = Assert.Single(package.Instances);
        Assert.Equal(Path.Combine(Root, "Mixed"), artifactInstance.Path);
        Assert.Equal(artifactInstance.Path, packageInstance.Path);
        Assert.NotEqual(artifact.Key, package.Key);
        Assert.Contains(artifactInstance.Evidence, e => e.Detail.Contains("extension.vsixmanifest", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(artifactInstance.Evidence, e => e.Detail.Contains("[Content_Types].xml", StringComparison.OrdinalIgnoreCase));
        foreach (var instance in new[] { artifactInstance, packageInstance })
        {
            Assert.Null(instance.MainExecutable);
            Assert.Null(instance.CatalogId);
            Assert.Null(instance.PassportId);
            Assert.Empty(instance.Executables);
            Assert.All(instance.Evidence, e => Assert.False(e.Confirmed));
        }
        Assert.True(modules.SetEnabled(ModuleRegistry.ArtifactModule, false));
        var disabled = IndexedCards.Build(index, settings: settings, modules: modules).Cards;
        var remaining = Assert.Single(disabled);
        Assert.Equal(package.Key, remaining.Key);
        Assert.Equal("Unresolved", remaining.Kind);
        Assert.Contains(remaining.Instances[0].Evidence, e => e.Detail == "PackageManifestSet");
    }

    [Fact]
    public void ExtensionSupportSelectionIsStableAndPreservesObservationTimes()
    {
        var settings = Parse(ShippedDocument());
        var manifestTime = Epoch.AddMinutes(1);
        var supportTime = Epoch.AddMinutes(2);
        var contentTime = Epoch.AddMinutes(3);
        var index = Index([
            Dir("DllOnly"),
            FileEntry(@"DllOnly\extension.vsixmanifest") with { LastSeenUtc = manifestTime },
            FileEntry(@"DllOnly\z.dll"),
            FileEntry(@"DllOnly\Alpha.DLL") with { LastSeenUtc = supportTime },
            FileEntry(@"DllOnly\aardvark.dll", true),
            Dir("WithTypes"),
            FileEntry(@"WithTypes\extension.vsixmanifest") with { LastSeenUtc = manifestTime },
            FileEntry(@"WithTypes\Alpha.dll") with { LastSeenUtc = supportTime },
            FileEntry(@"WithTypes\[Content_Types].xml") with { LastSeenUtc = contentTime }
        ]);
        foreach (var entries in new[] { index.Entries, index.Entries.Reverse().ToArray() })
        {
            var artifacts = Artifacts(index with { Entries = entries }, settings);
            var dll = artifacts[Path.Combine(Root, "DllOnly")].Evidence;
            var types = artifacts[Path.Combine(Root, "WithTypes")].Evidence;
            Assert.Equal(manifestTime, Assert.Single(dll, e => e.Detail == "Extension manifest: extension.vsixmanifest").ObservedUtc);
            Assert.Equal(supportTime, Assert.Single(dll, e => e.Detail == "Extension support: Alpha.DLL").ObservedUtc);
            Assert.Equal(manifestTime, Assert.Single(types, e => e.Detail == "Extension manifest: extension.vsixmanifest").ObservedUtc);
            Assert.Equal(contentTime, Assert.Single(types, e => e.Detail == "Extension support: [Content_Types].xml").ObservedUtc);
            Assert.DoesNotContain(dll, e => e.Detail.Contains("aardvark.dll", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void CustomSettingsAndRulesShareOneArtifactAndRespectModuleDisable()
    {
        var doc = ShippedDocument();
        doc["folders"]!["plugin"] = new JsonArray("AudioBits");
        doc["artifacts"]!["pluginExtensions"] = new JsonArray(".sound");
        doc["artifacts"]!["extensionManifest"] = "addon.manifest";
        doc["artifacts"]!["extensionContentTypes"] = "types.map";
        doc["artifacts"]!["assemblyExtension"] = ".assembly";
        doc["artifactRules"] = JsonNode.Parse("""
            [{"id":"custom","folder":"AudioBits","file":"Suite.*","kind":"Plugin"}]
            """);
        var settings = Parse(doc);
        var index = Index([
            Dir("AudioBits"), Dir(@"AudioBits\Suite.SOUND"), FileEntry(@"AudioBits\Loose.sound"),
            Dir("CustomTypes"), FileEntry(@"CustomTypes\ADDON.MANIFEST"), FileEntry(@"CustomTypes\TYPES.MAP"),
            Dir("CustomAssembly"), FileEntry(@"CustomAssembly\addon.manifest"), FileEntry(@"CustomAssembly\thing.assembly"),
            Dir("Old"), FileEntry(@"Old\extension.vsixmanifest"), FileEntry(@"Old\[Content_Types].xml")
        ]);
        var modules = ModuleRegistry.CreateBundled(settings);
        var artifacts = Artifacts(index, settings, modules);
        AssertHint(artifacts, @"AudioBits\Suite.SOUND");
        Assert.Contains(artifacts[Path.Combine(Root, @"AudioBits\Suite.SOUND")].Evidence,
            e => e.Source == "Configured artifact rule: custom");
        AssertHint(artifacts, @"AudioBits\Loose.sound");
        AssertHint(artifacts, "CustomTypes", "FilenameHint", "ADDON.MANIFEST", "TYPES.MAP");
        AssertHint(artifacts, "CustomAssembly", "FilenameHint", "addon.manifest", "thing.assembly");
        Assert.Equal(4, artifacts.Count);
        Assert.True(modules.SetEnabled(ModuleRegistry.ArtifactModule, false));
        Assert.Empty(Artifacts(index, settings, modules));
    }
}

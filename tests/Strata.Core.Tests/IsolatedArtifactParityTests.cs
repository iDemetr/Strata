using System.Text;
using System.Text.Json;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedArtifactParityTests
{
    [Fact]
    public void DirectArtifactsAndIndexedHintsRemainSeparateFromLaunchEvidence()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        fixture.DirectoryAt("Collection/Host");
        fixture.DirectoryAt("Collection/Host/Plugins");
        fixture.DirectoryAt("Collection/Host/Plugins/Instrument.vst3");
        fixture.DirectoryAt("Collection/Host/Extensions");
        fixture.DirectoryAt("Collection/Host/Extensions/Addon");
        fixture.DirectoryAt("Collection/Incomplete");
        fixture.DirectoryAt("Collection/WindowsPackage");
        void Write(string path) => fixture.Write(path, Encoding.UTF8.GetBytes("fictional " + path));
        Write("Collection/Host/Extensions/Addon/extension.vsixmanifest");
        Write("Collection/Host/Extensions/Addon/addon.dll");
        Write("Collection/Incomplete/extension.vsixmanifest");
        Write("Collection/WindowsPackage/AppxManifest.xml");
        Write("Collection/WindowsPackage/AppxBlockMap.xml");

        var root = fixture.PathFor("Collection");
        var plugin = fixture.PathFor("Collection/Host/Plugins/Instrument.vst3");
        var extension = fixture.PathFor("Collection/Host/Extensions/Addon");
        var incomplete = fixture.PathFor("Collection/Incomplete");
        var package = fixture.PathFor("Collection/WindowsPackage");
        var direct = ApplicationDiscovery.Browse([root]);
        Assert.Contains(direct.Artifacts, a => a.Path == plugin && a.Kind == DiscoveredArtifactKind.Plugin);
        Assert.Contains(direct.Artifacts, a => a.Path == extension && a.Kind == DiscoveredArtifactKind.Extension);
        Assert.Contains(direct.Artifacts, a => a.Path == package && a.Kind == DiscoveredArtifactKind.WindowsPackage);
        Assert.DoesNotContain(direct.Artifacts, a => a.Path == incomplete);
        Assert.Empty(direct.Library.Products);

        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [root]);
        var cards = IndexedCards.Build(index).Cards;
        var pluginCard = Assert.Single(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == plugin);
        var extensionCard = Assert.Single(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == extension);
        foreach (var card in new[] { pluginCard, extensionCard })
        {
            var instance = Assert.Single(card.Instances);
            Assert.Equal("FilenameHint", instance.State);
            Assert.Null(instance.MainExecutable);
            Assert.Empty(instance.Executables);
            Assert.DoesNotContain(instance.Evidence, e => e.Confirmed);
        }
        Assert.Equal([DiscoveredArtifactKind.Plugin], pluginCard.Instances[0].ArtifactKinds);
        Assert.Equal([DiscoveredArtifactKind.Extension], extensionCard.Instances[0].ArtifactKinds);
        Assert.DoesNotContain(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == incomplete);
        Assert.DoesNotContain(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == package);
        var packageInstance = Assert.Single(cards.SelectMany(c => c.Instances), i => i.Path == package &&
            i.Evidence.Any(e => e.Detail == "PackageManifestSet"));
        Assert.Null(packageInstance.MainExecutable);
        Assert.Equal([DiscoveredArtifactKind.WindowsPackage], packageInstance.ArtifactKinds);
        Assert.Empty(packageInstance.Executables);
        Assert.DoesNotContain(packageInstance.Evidence, e => e.Confirmed);
    }

    [Fact]
    public void OverlappingArtifactRulesPreserveKindsAndEvidenceAcrossBrowseAndIndex()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("Collection");
        fixture.Write("Collection/Fiction.nupkg", Encoding.UTF8.GetBytes("fictional package"));
        var path = fixture.PathFor("Collection/Fiction.nupkg");
        var defaults = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));
        var additions = Encoding.UTF8.GetBytes("""
            {
              "version": 1,
              "artifactRules": [
                {"id":"fiction-plugin-a","file":"*.nupkg","kind":"Plugin"},
                {"id":"fiction-plugin-b","file":"Fiction.*","kind":"Plugin"},
                {"id":"fiction-extension","file":"*.nupkg","kind":"Extension"}
              ]
            }
            """);
        var modules = ModuleRegistry.CreateBundledFromSettings(defaults, additions);
        var direct = ApplicationDiscovery.Browse([root], modules);
        var artifacts = direct.Artifacts.Where(a => a.Path == path).ToArray();
        Assert.Equal(3, artifacts.Length);
        var plugin = Assert.Single(artifacts, a => a.Kind == DiscoveredArtifactKind.Plugin);
        Assert.Contains("Configured artifact rule: fiction-plugin-a", plugin.Evidence);
        Assert.Contains("Configured artifact rule: fiction-plugin-b", plugin.Evidence);
        Assert.Contains("Configured artifact rule: fiction-extension",
            Assert.Single(artifacts, a => a.Kind == DiscoveredArtifactKind.Extension).Evidence);
        Assert.Single(artifacts, a => a.Kind == DiscoveredArtifactKind.NuGetPackage);
        Assert.Empty(direct.Library.Products);

        var indexPath = fixture.FileAt("index.db");
        PathIndex.Refresh(indexPath, [root]);
        var index = PathIndex.Load(indexPath);
        var card = Assert.Single(modules.BuildIndexedCards(index).Cards,
            c => c.Kind == "Artifact" && c.Instances.Any(i => i.Path == path));
        var instance = Assert.Single(card.Instances);
        Assert.Equal([DiscoveredArtifactKind.Plugin, DiscoveredArtifactKind.Extension, DiscoveredArtifactKind.NuGetPackage],
            instance.ArtifactKinds);
        Assert.Equal(artifacts.Select(a => a.Kind), instance.ArtifactKinds);
        Assert.Contains(instance.Evidence, e => e.Detail == "Filename extension: .nupkg");
        using var output = new StringWriter();
        Assert.True(IndexedCardCommands.Run(["index", "cards", indexPath], modules, output));
        using var report = JsonDocument.Parse(output.ToString());
        var kinds = report.RootElement.GetProperty("cards")[0].GetProperty("instances")[0].GetProperty("artifactKinds");
        Assert.Equal(new[] { "Plugin", "Extension", "NuGetPackage" }, kinds.EnumerateArray().Select(k => k.GetString()));
        foreach (var id in new[] { "fiction-plugin-a", "fiction-plugin-b", "fiction-extension" })
            Assert.Contains(instance.Evidence, e => e.Source == "Configured artifact rule: " + id && !e.Confirmed);
        Assert.Null(instance.MainExecutable);
        Assert.Empty(instance.Executables);
        Assert.DoesNotContain(instance.Evidence, e => e.Confirmed);
    }
}

using System.Text;
using CORE.Indexing;
using CORE.Library;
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
        Assert.DoesNotContain(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == incomplete);
        Assert.DoesNotContain(cards, c => c.Kind == "Artifact" && c.Instances[0].Path == package);
        var packageInstance = Assert.Single(cards.SelectMany(c => c.Instances), i => i.Path == package &&
            i.Evidence.Any(e => e.Detail == "PackageManifestSet"));
        Assert.Null(packageInstance.MainExecutable);
        Assert.Empty(packageInstance.Executables);
        Assert.DoesNotContain(packageInstance.Evidence, e => e.Confirmed);
    }
}

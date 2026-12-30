using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PackageBoundaryTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NestedArtifactCannotSupplyParentLaunchTarget(bool vsix, bool host)
    {
        const string root = @"Q:\Fiction";
        const string orbit = root + @"\Orbit";
        const string bin = orbit + @"\bin";
        const string nested = bin + @"\Orbit.exe";
        var now = DateTimeOffset.UnixEpoch;
        IndexEntry[] entries =
        [
            new(root, true, null, now, false),
            new(orbit, true, null, now, false),
            new(bin, true, null, now, false),
            new(nested, false, now, now, false),
            new(bin + (vsix ? @"\extension.vsixmanifest" : @"\AppxManifest.xml"), false, now, now, false),
            new(bin + (vsix ? @"\[Content_Types].xml" : @"\AppxBlockMap.xml"), false, now, now, false),
            .. (host ? new IndexEntry[] { new(orbit + @"\Orbit.exe", false, now, now, false) } : [])
        ];
        var result = IndexedRecognition.Recommend(new(1, [root], entries, [], now), orbit);
        Assert.Equal(host ? orbit + @"\Orbit.exe" : null, result.RecommendedTarget);
        Assert.Equal(0, Assert.Single(result.Alternatives, a => a.Path == nested).Score);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncompleteNestedArtifactDoesNotHideBinLaunchCandidate(bool vsix)
    {
        const string root = @"Q:\Fiction";
        const string orbit = root + @"\Orbit";
        const string bin = orbit + @"\bin";
        var now = DateTimeOffset.UnixEpoch;
        IndexEntry[] entries =
        [
            new(root, true, null, now, false),
            new(orbit, true, null, now, false),
            new(bin, true, null, now, false),
            new(bin + @"\Orbit.exe", false, now, now, false),
            new(bin + (vsix ? @"\extension.vsixmanifest" : @"\AppxManifest.xml"), false, now, now, false)
        ];
        Assert.Equal(bin + @"\Orbit.exe", IndexedRecognition.Recommend(new(1, [root], entries, [], now), orbit).RecommendedTarget);
    }

    [Theory]
    [InlineData("root", false)]
    [InlineData("split", true)]
    [InlineData("child", false)]
    public void PackageMarkersMustShareTheCandidateDirectory(string placement, bool mixedCase)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        fixture.DirectoryAt("Collection/Orbit");
        if (placement != "root") fixture.DirectoryAt("Collection/Orbit/bin");
        fixture.Write("Collection/Orbit/Orbit.exe", [1]);
        var first = mixedCase ? "aPPXMANIFEST.XML" : "AppxManifest.xml";
        var second = mixedCase ? "aPPXBLOCKMAP.XML" : "AppxBlockMap.xml";
        var firstDirectory = placement == "child" ? "Collection/Orbit/bin" : "Collection/Orbit";
        var secondDirectory = placement == "root" ? "Collection/Orbit" : "Collection/Orbit/bin";
        fixture.Write(firstDirectory + "/" + first, [1]);
        fixture.Write(secondDirectory + "/" + second, [2]);

        var collection = fixture.PathFor("Collection");
        var orbit = fixture.PathFor("Collection/Orbit");
        var browse = ApplicationDiscovery.Browse([collection]);
        Assert.Empty(browse.Issues);
        var entry = Assert.Single(browse.Entries, e => e.Path == orbit);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [collection]);
        var recommendation = IndexedRecognition.Recommend(index, orbit);
        var indexed = Assert.Single(IndexedRecognition.Build(index), e => e.Path == orbit);

        if (placement == "root")
        {
            Assert.Equal(DiscoveryDisposition.Package, entry.Disposition);
            Assert.Null(entry.MainExecutable);
            Assert.DoesNotContain(orbit, browse.Library.Products.Keys);
            Assert.Null(recommendation.RecommendedTarget);
            Assert.Contains("PackageManifestSet", indexed.Reasons);
            Assert.Equal(IndexedRecognitionKind.Unresolved, indexed.Classification);
            Assert.Null(indexed.MainExecutable);
        }
        else
        {
            Assert.NotEqual(DiscoveryDisposition.Package, entry.Disposition);
            Assert.Equal(Path.Combine(orbit, "Orbit.exe"), entry.MainExecutable);
            Assert.Equal(Path.Combine(orbit, "Orbit.exe"), recommendation.RecommendedTarget);
            Assert.DoesNotContain("PackageManifestSet", indexed.Reasons);
            if (placement == "child")
            {
                var child = Assert.Single(IndexedRecognition.Build(index), e => e.Path == fixture.PathFor("Collection/Orbit/bin"));
                Assert.Contains("PackageManifestSet", child.Reasons);
            }
        }
    }

    [Fact]
    public void CustomPackageNamesAreMatchedWithinOneDirectory()
    {
        var defaults = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var document = JsonNode.Parse(File.ReadAllBytes(defaults))!.AsObject();
        document["artifacts"]!["packageFiles"] = new JsonArray("Bundle.xml", "Catalog.xml");
        var settings = PluginSettings.Parse(Encoding.UTF8.GetBytes(document.ToJsonString()));
        const string folder = @"Q:\Fiction\Orbit";
        CandidateFile Candidate(string relative) => new(Path.Combine(folder, relative), true);
        var exe = Candidate("Orbit.exe");
        var together = ApplicationDiscovery.Recognize(new(folder,
            [exe, Candidate("bUNDLE.XML"), Candidate("cATALOG.XML")], 1), settings);
        var split = ApplicationDiscovery.Recognize(new(folder,
            [exe, Candidate("Bundle.xml"), Candidate(@"bin\Catalog.xml")], 1), settings);
        Assert.Equal(DiscoveryDisposition.Package, together.Disposition);
        Assert.Null(together.MainExecutable);
        Assert.NotEqual(DiscoveryDisposition.Package, split.Disposition);
        Assert.Equal(exe.Path, split.MainExecutable);
    }
}

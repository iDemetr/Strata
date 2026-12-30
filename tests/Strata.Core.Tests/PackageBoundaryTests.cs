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
    [InlineData("plain", true)]
    [InlineData("appx", false)]
    [InlineData("vsix-dll", false)]
    [InlineData("vsix-content", false)]
    [InlineData("stale-directory", false)]
    [InlineData("missing-directory", false)]
    [InlineData("stale-manifest", false)]
    public void ArchitectureCorroborationRequiresCompleteCurrentUnambiguousEvidence(string scenario, bool promoted)
    {
        const string root = @"Q:\Fiction\Collection";
        const string orbit = root + @"\Orbit";
        const string x64 = orbit + @"\x64";
        var now = DateTimeOffset.UnixEpoch;
        var entries = new System.Collections.Generic.List<IndexEntry>
        {
            new(root, true, null, now, false),
            new(orbit, true, null, now, false),
            new(orbit + @"\Orbit.exe", false, now, now, false),
            new(x64 + @"\Orbit.exe", false, now, now, false)
        };
        if (scenario != "missing-directory")
            entries.Add(new(x64, true, null, now, scenario == "stale-directory"));
        if (scenario is "appx" or "stale-manifest")
        {
            entries.Add(new(x64 + @"\AppxManifest.xml", false, now, now, scenario == "stale-manifest"));
            entries.Add(new(x64 + @"\AppxBlockMap.xml", false, now, now, false));
        }
        if (scenario is "vsix-dll" or "vsix-content")
        {
            entries.Add(new(x64 + @"\extension.vsixmanifest", false, now, now, false));
            entries.Add(new(x64 + (scenario == "vsix-dll" ? @"\Companion.dll" : @"\[Content_Types].xml"),
                false, now, now, false));
        }
        var parent = Assert.Single(IndexedRecognition.Build(new(1, [root], entries.ToArray(), [], now)), e => e.Path == orbit);
        Assert.Equal(promoted ? orbit + @"\Orbit.exe" : null, parent.MainExecutable);
    }

    [Theory]
    [InlineData("plain", true)]
    [InlineData("appx", false)]
    [InlineData("vsix", false)]
    public void PortableHostRequiresAnUnambiguousArchitectureCopy(string scenario, bool promoted)
    {
        const string orbit = @"Q:\Fiction\Collection\Orbit Portable";
        const string x64 = orbit + @"\x64";
        var files = new System.Collections.Generic.List<CandidateFile>
        {
            new(orbit + @"\Orbit.exe", true),
            new(x64 + @"\Orbit.exe", false)
        };
        if (scenario == "appx")
        {
            files.Add(new(x64 + @"\AppxManifest.xml", false));
            files.Add(new(x64 + @"\AppxBlockMap.xml", false));
        }
        if (scenario == "vsix")
        {
            files.Add(new(x64 + @"\extension.vsixmanifest", false));
            files.Add(new(x64 + @"\Companion.dll", false));
        }
        var recognized = ApplicationDiscovery.Recognize(new(orbit, files, Depth: 2));
        Assert.Equal(promoted ? orbit + @"\Orbit.exe" : null, recognized.MainExecutable);
    }

    [Theory]
    [InlineData("ui", "AppxManifest.xml", "AppxBlockMap.xml")]
    [InlineData("x64", "AppxManifest.xml", "AppxBlockMap.xml")]
    [InlineData("ui", "extension.vsixmanifest", "Companion.dll")]
    [InlineData("x64", "extension.vsixmanifest", "Companion.dll")]
    [InlineData("ui", "extension.vsixmanifest", "[Content_Types].xml")]
    [InlineData("x64", "extension.vsixmanifest", "[Content_Types].xml")]
    public void NestedArtifactInNonLaunchLocationIsRetainedWithoutRecommendation(string location, string marker, string companion)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        var orbit = fixture.DirectoryAt("Collection/Orbit");
        var nested = fixture.DirectoryAt("Collection/Orbit/" + location);
        var relative = "Collection/Orbit/" + location + "/";
        fixture.Write(relative + "Orbit.exe", [1]);
        fixture.Write(relative + marker, [2]);
        fixture.Write(relative + companion, [3]);

        var collection = fixture.PathFor("Collection");
        var browse = ApplicationDiscovery.Browse([collection]);
        Assert.Empty(browse.Issues);
        var direct = LaunchRanking.Explain(Assert.Single(browse.Entries, e => e.Path == orbit));
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [collection]);
        var indexed = IndexedRecognition.Recommend(index, orbit);
        foreach (var result in new[] { direct, indexed })
        {
            Assert.Null(result.RecommendedTarget);
            Assert.Equal(0, Assert.Single(result.Alternatives, a => a.Path == Path.Combine(nested, "Orbit.exe")).Score);
        }
    }

    [Theory]
    [InlineData("AppxManifest.xml")]
    [InlineData("extension.vsixmanifest")]
    public void IncompleteBinMarkerAllowsRecommendation(string marker)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        var orbit = fixture.DirectoryAt("Collection/Orbit");
        var bin = fixture.DirectoryAt("Collection/Orbit/bin");
        fixture.Write("Collection/Orbit/bin/Orbit.exe", [1]);
        fixture.Write("Collection/Orbit/bin/" + marker, [2]);
        var collection = fixture.PathFor("Collection");
        var browse = ApplicationDiscovery.Browse([collection]);
        Assert.Empty(browse.Issues);
        var direct = LaunchRanking.Explain(Assert.Single(browse.Entries, e => e.Path == orbit));
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [collection]);
        var indexed = IndexedRecognition.Recommend(index, orbit);
        Assert.Equal(Path.Combine(bin, "Orbit.exe"), direct.RecommendedTarget);
        Assert.Equal(Path.Combine(bin, "Orbit.exe"), indexed.RecommendedTarget);
    }

    [Fact]
    public void ValidBinCandidateWinsOverNestedUiPackage()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        var orbit = fixture.DirectoryAt("Collection/Orbit");
        var bin = fixture.DirectoryAt("Collection/Orbit/bin");
        var ui = fixture.DirectoryAt("Collection/Orbit/ui");
        fixture.Write("Collection/Orbit/bin/Orbit.exe", [1]);
        fixture.Write("Collection/Orbit/ui/Orbit.exe", [2]);
        fixture.Write("Collection/Orbit/ui/AppxManifest.xml", [3]);
        fixture.Write("Collection/Orbit/ui/AppxBlockMap.xml", [4]);
        var collection = fixture.PathFor("Collection");
        var browse = ApplicationDiscovery.Browse([collection]);
        Assert.Empty(browse.Issues);
        var direct = LaunchRanking.Explain(Assert.Single(browse.Entries, e => e.Path == orbit));
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [collection]);
        var indexed = IndexedRecognition.Recommend(index, orbit);
        foreach (var result in new[] { direct, indexed })
        {
            Assert.Equal(Path.Combine(bin, "Orbit.exe"), result.RecommendedTarget);
            Assert.Equal(0, Assert.Single(result.Alternatives, a => a.Path == Path.Combine(ui, "Orbit.exe")).Score);
        }
    }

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

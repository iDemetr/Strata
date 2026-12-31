using System.Text;
using System.Text.Json.Nodes;
using CORE.Library;
using CORE.Indexing;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class LaunchRankingSettingsTests
{
    private static JsonObject Document()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        return JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    }

    private static PluginSettings Parse(JsonObject doc) =>
        PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));

    // These are fictional observations. No target paths are opened or resolved.
    private static DiscoveryEntry Entry(string product, string file)
    {
        var root = Path.Combine(@"Q:\Fiction", product);
        return new(root, product, TypeEntity.Application, DiscoveryStatus.FolderRunnable, null, [], [], false)
        {
            Disposition = DiscoveryDisposition.Product,
            ExecutableHypotheses = [new(Path.Combine(root, file), ExecutableRole.PossibleProduct, "", [])]
        };
    }

    [Fact]
    public void ExternalSuffixesChangeOnlyMatchingLaunchHypotheses()
    {
        var doc = Document();
        doc["launchRanking"]!["supportSuffixes"]!.AsArray().Add("SENTINEL");
        var settings = Parse(doc);
        var entry = Entry("Orbit", "OrbitSentinel.exe");
        Assert.Equal("Support", Assert.Single(LaunchRanking.Explain(entry, settings).Alternatives).Context);
        Assert.NotEqual("Support", Assert.Single(LaunchRanking.Explain(entry).Alternatives).Context);

        var near = Entry("Orbit", "OrbitSentinelExtra.exe");
        Assert.NotEqual("Support", Assert.Single(LaunchRanking.Explain(near, settings).Alternatives).Context);
    }

    [Fact]
    public void ArchitectureSuffixesAreNormalizedAndLongestFirst()
    {
        var doc = Document();
        doc["launchRanking"]!["architectureSuffixes"]!.AsArray().Add("Z-64");
        var settings = Parse(doc);
        var suffixes = settings.LaunchRanking.ArchitectureSuffixes;
        Assert.Contains("Z64", suffixes);
        Assert.True(suffixes.IndexOf("Z64") < suffixes.IndexOf("64"));

        var entry = Entry("Orbit", "OrbitZ64.exe");
        var baseline = LaunchRanking.Explain(entry, settings);
        var path = Path.Combine(entry.Path, "OrbitZ64.exe");
        var fields = new Dictionary<string, ExecutableMetadata>
        {
            [path] = new("Orbit", "Publisher", "Orbit.exe", "1", "1")
        };
        var ranked = PeLaunchRanking.Apply(entry, baseline, fields, settings);
        Assert.Equal(Assert.Single(baseline.Alternatives).Score + 4, Assert.Single(ranked.Alternatives).Score);
        var defaultRanked = PeLaunchRanking.Apply(entry, LaunchRanking.Explain(entry), fields, Parse(Document()));
        Assert.DoesNotContain(Assert.Single(defaultRanked.Alternatives).Reasons, r => r.Contains("(+4)"));
    }

    [Fact]
    public void ExternalTechnicalNamesBlockOnlyMatchingPeRecovery()
    {
        var doc = Document();
        doc["launchRanking"]!["technicalNames"]!.AsArray().Add("DISKINFO");
        var settings = Parse(doc);
        var entry = Entry("CrystalDiskInfo", "DiskInfo.exe");
        var path = Path.Combine(entry.Path, "DiskInfo.exe");
        var fields = new Dictionary<string, ExecutableMetadata>
        {
            [path] = new(entry.Name, "Publisher", "DiskInfo.exe", "1", "1")
        };
        Assert.Equal(path, PeLaunchRanking.Apply(entry, LaunchRanking.Explain(entry), fields, Parse(Document())).RecommendedTarget);
        Assert.Null(PeLaunchRanking.Apply(entry, LaunchRanking.Explain(entry, settings), fields, settings).RecommendedTarget);

        var other = Entry("CrystalOtherInfo", "OtherInfo.exe");
        var otherFields = new Dictionary<string, ExecutableMetadata>
        {
            [Path.Combine(other.Path, "OtherInfo.exe")] = new(other.Name, "Publisher", "OtherInfo.exe", "1", "1")
        };
        Assert.NotNull(PeLaunchRanking.Apply(other, LaunchRanking.Explain(other, settings), otherFields, settings).RecommendedTarget);
    }

    [Fact]
    public void ExternalUtilityAndInterfaceSuffixesClassifyOnlyExactSuffixes()
    {
        var doc = Document();
        doc["launchRanking"]!["utilitySuffixes"]!.AsArray().Add("UTILITY");
        doc["launchRanking"]!["interfaceSuffixes"]!.AsArray().Add("PANEL");
        var settings = Parse(doc);
        RankedExecutable Rank(string file) =>
            Assert.Single(LaunchRanking.Explain(Entry("Orbit", file), settings).Alternatives);

        Assert.Equal("Utility", Rank("OrbitUtility.exe").Context);
        Assert.Equal(0, Rank("OrbitUtility.exe").Score);
        Assert.Equal("UI", Rank("OrbitPanel.exe").Context);
        Assert.Equal(201, Rank("OrbitPanel.exe").Score);
        Assert.NotEqual("Utility", Rank("OrbitUtilityExtra.exe").Context);
        Assert.NotEqual("UI", Rank("OrbitPanelExtra.exe").Context);
    }

    [Fact]
    public void CustomLauncherSuffixReplacesDefaultInDirectAndIndexedRecognition()
    {
        var doc = Document();
        doc["launchRanking"]!["launcherSuffixes"] = new JsonArray("Start-Hub");
        var settings = Parse(doc);
        Assert.Equal("STARTHUB", Assert.Single(settings.LaunchRanking.LauncherSuffixes));

        const string root = @"Q:\Fiction";
        const string folder = root + @"\Orbit";
        var now = DateTimeOffset.UnixEpoch;
        LaunchRecommendation Direct(params string[] files) => LaunchRanking.Explain(
            ApplicationDiscovery.Recognize(new(folder, files.Select(f => new CandidateFile(folder + @"\" + f, true)).ToArray()), settings), settings);
        LaunchRecommendation Indexed(params string[] files) => IndexedRecognition.Recommend(
            new PathIndexDocument(1, [root], [new(root, true, null, now, false),
                new(folder, true, null, now, false),
                .. files.Select(f => new IndexEntry(folder + @"\" + f, false, null, now, false))], [], now), folder, settings);

        foreach (var file in new[] { "OrbitStartHub.exe", "Orbit-Start_Hub.EXE", "OrbitLauncher.exe", "OrbitStartHubExtra.exe" })
        {
            var direct = Direct(file);
            var indexed = Indexed(file);
            Assert.Equal(direct.Alternatives.Select(a => (a.Path, a.Context, a.Score)),
                indexed.Alternatives.Select(a => (a.Path, a.Context, a.Score)));
            var rank = Assert.Single(direct.Alternatives);
            if (file is "OrbitStartHub.exe" or "Orbit-Start_Hub.EXE")
            {
                Assert.Equal("Launcher", rank.Context);
                Assert.Equal(201, rank.Score);
            }
            else
            {
                Assert.NotEqual("Launcher", rank.Context);
                Assert.NotEqual(201, rank.Score);
            }
        }

        var paired = Direct("Orbit.exe", "OrbitStartHub.exe");
        var indexedPair = Indexed("Orbit.exe", "OrbitStartHub.exe");
        Assert.Equal(folder + @"\Orbit.exe", paired.RecommendedTarget);
        Assert.Equal(paired.RecommendedTarget, indexedPair.RecommendedTarget);
        Assert.Equal(paired.Alternatives.Select(a => (a.Path, a.Context, a.Score)),
            indexedPair.Alternatives.Select(a => (a.Path, a.Context, a.Score)));
        var launcher = Assert.Single(paired.Alternatives, a => a.Path.EndsWith("OrbitStartHub.exe"));
        Assert.Equal("Launcher", launcher.Context);
        Assert.Equal(ExecutableRole.PossibleComponent, launcher.Role);
    }

    [Fact]
    public void ExternalShellsRequireTwoDistinctSuffixes()
    {
        var doc = Document();
        doc["launchRanking"]!["shellSuffixes"]!.AsArray().Add("ALPHA");
        doc["launchRanking"]!["shellSuffixes"]!.AsArray().Add("BETA");
        var settings = Parse(doc);
        var entry = Entry("Orbit", "OrbitAlpha.exe");
        var alpha = Assert.Single(LaunchRanking.Explain(entry, settings).Alternatives);
        Assert.Equal("Utility", alpha.Context);
        Assert.Equal(0, alpha.Score);

        var hypothesis = Assert.Single(entry.ExecutableHypotheses);
        var peers = entry with { ExecutableHypotheses = [hypothesis,
            hypothesis with { Path = Path.Combine(entry.Path, "OrbitBeta.exe") }] };
        var result = LaunchRanking.Explain(peers, settings);
        Assert.True(result.Tied);
        Assert.Null(result.RecommendedTarget);
        Assert.All(result.Alternatives, a => Assert.Equal("Shell", a.Context));

        var duplicate = peers with { ExecutableHypotheses = [hypothesis,
            hypothesis with { Path = Path.Combine(entry.Path, "nested", "OrbitAlpha.exe") }] };
        Assert.DoesNotContain(LaunchRanking.Explain(duplicate, settings).Alternatives, a => a.Context == "Shell");
    }

    [Fact]
    public void RemovingClientDisablesFinalWordInference()
    {
        var doc = Document();
        doc["launchRanking"]!["interfaceSuffixes"] = new JsonArray("UI", "GUI");
        var settings = Parse(doc);
        var entry = Entry("Publisher Space", "SpaceClient.exe");
        var normal = Assert.Single(LaunchRanking.Explain(entry, Parse(Document())).Alternatives);
        Assert.Equal("UI", normal.Context);
        Assert.Equal(191, normal.Score);
        var changed = Assert.Single(LaunchRanking.Explain(entry, settings).Alternatives);
        Assert.Equal(0, changed.Score);
        Assert.NotEqual("UI", changed.Context);
    }

    [Theory]
    [InlineData("architectureSuffixes")]
    [InlineData("supportSuffixes")]
    [InlineData("technicalNames")]
    [InlineData("utilitySuffixes")]
    [InlineData("interfaceSuffixes")]
    [InlineData("shellSuffixes")]
    [InlineData("launcherSuffixes")]
    public void RejectsMissingMalformedAndNormalizedDuplicates(string group)
    {
        var doc = Document();
        doc["launchRanking"]!.AsObject().Remove(group);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        doc = Document();
        doc["launchRanking"]![group] = new JsonArray("A", null);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        doc = Document();
        doc["launchRanking"]![group] = new JsonArray("Foo-Bar", "foobar");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        doc = Document();
        doc["launchRanking"]![group] = new JsonArray("---");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Theory]
    [InlineData("architectureSuffixes", "interfaceSuffixes")]
    [InlineData("architectureSuffixes", "utilitySuffixes")]
    [InlineData("architectureSuffixes", "shellSuffixes")]
    [InlineData("interfaceSuffixes", "utilitySuffixes")]
    [InlineData("interfaceSuffixes", "shellSuffixes")]
    [InlineData("utilitySuffixes", "shellSuffixes")]
    [InlineData("launcherSuffixes", "architectureSuffixes")]
    [InlineData("launcherSuffixes", "supportSuffixes")]
    [InlineData("launcherSuffixes", "interfaceSuffixes")]
    [InlineData("launcherSuffixes", "utilitySuffixes")]
    [InlineData("launcherSuffixes", "shellSuffixes")]
    public void RejectsNormalizedOverlapBetweenRoleGroups(string first, string second)
    {
        var doc = Document();
        doc["launchRanking"]![first]!.AsArray().Add("Novel-Role");
        doc["launchRanking"]![second]!.AsArray().Add("novelrole");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void RejectsMissingRankingSection()
    {
        var doc = Document();
        doc.Remove("launchRanking");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Theory]
    [InlineData("binaryDirectories")]
    [InlineData("interfaceDirectories")]
    public void RecognitionDirectoriesAreRequiredLiteralNames(string group)
    {
        var doc = Document();
        doc["recognition"]!.AsObject().Remove(group);
        Assert.Throws<InvalidDataException>(() => Parse(doc));
        foreach (var invalid in new[] { "", " bin", "bin ", "../bin", "bin.", "bin*", "bin\\child" })
        {
            doc = Document();
            doc["recognition"]![group] = new JsonArray(invalid);
            Assert.Throws<InvalidDataException>(() => Parse(doc));
        }
        doc = Document();
        doc["recognition"]![group] = new JsonArray("Payload", "payload");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Theory]
    [InlineData("interfaceDirectories")]
    [InlineData("architectures")]
    [InlineData("supportDirectories")]
    public void RecognitionDirectoryRolesCannotOverlap(string other)
    {
        var doc = Document();
        doc["recognition"]!["binaryDirectories"] = new JsonArray("Payload Files");
        doc["recognition"]![other]!.AsArray().Add("payload files");
        Assert.Throws<InvalidDataException>(() => Parse(doc));
    }

    [Fact]
    public void CustomLocationsReplaceDefaultsInDirectAndIndexedRecognition()
    {
        var doc = Document();
        doc["recognition"]!["binaryDirectories"] = new JsonArray("Payload Files");
        doc["recognition"]!["interfaceDirectories"] = new JsonArray("Frontend");
        var settings = Parse(doc);
        using var fixture = new ConfinedFixture();
        var collection = fixture.DirectoryAt("Collection");
        var orbit = fixture.DirectoryAt("Collection/Orbit");
        var payload = fixture.DirectoryAt("Collection/Orbit/Payload Files");
        fixture.DirectoryAt("Collection/Orbit/Payload Files/x64");
        fixture.DirectoryAt("Collection/Orbit/Frontend");
        fixture.DirectoryAt("Collection/Orbit/bin");
        fixture.DirectoryAt("Collection/Orbit/ui");
        fixture.Write("Collection/Orbit/Payload Files/x64/Orbit.exe", [1]);
        fixture.Write("Collection/Orbit/Frontend/Orbit.exe", [2]);
        fixture.Write("Collection/Orbit/bin/Old.exe", [3]);
        fixture.Write("Collection/Orbit/ui/Old.exe", [4]);

        var issues = new List<DiscoveryIssue>();
        var candidate = Assert.Single(CollectionFolderSource.Enumerate([collection], issues, settings),
            c => c.Path == orbit);
        Assert.Empty(issues);
        Assert.Contains(candidate.Files, f => f.LaunchLocation &&
            f.Path == fixture.PathFor("Collection/Orbit/Payload Files/x64/Orbit.exe"));
        Assert.Contains(candidate.Files, f => !f.LaunchLocation &&
            f.Path == fixture.PathFor("Collection/Orbit/Frontend/Orbit.exe"));
        Assert.DoesNotContain(candidate.Files, f => f.LaunchLocation &&
            f.Path == fixture.PathFor("Collection/Orbit/bin/Old.exe"));
        var direct = LaunchRanking.Explain(ApplicationDiscovery.Recognize(candidate, settings), settings);
        var ui = fixture.PathFor("Collection/Orbit/Frontend/Orbit.exe");
        Assert.Equal("UI", Assert.Single(direct.Alternatives, a => a.Path == ui).Context);
        var index = PathIndex.Refresh(fixture.FileAt("index.json"), [collection]);
        var indexed = IndexedRecognition.Recommend(index, orbit, settings);
        Assert.Equal(direct.RecommendedTarget, indexed.RecommendedTarget);
        Assert.Equal(direct.Alternatives.Select(a => (a.Path, a.Context, a.Score)),
            indexed.Alternatives.Select(a => (a.Path, a.Context, a.Score)));

        var split = index with { Roots = [collection, payload] };
        var withoutPayload = IndexedRecognition.Recommend(split, orbit, settings);
        Assert.DoesNotContain(withoutPayload.Alternatives,
            a => a.Path.StartsWith(payload + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        var arch = fixture.PathFor("Collection/Orbit/Payload Files/x64");
        var incomplete = index with { Entries = index.Entries.Where(e => e.Path != arch).ToArray() };
        Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(incomplete, orbit, settings));
        var missingBinary = index with { Entries = index.Entries.Where(e => e.Path != payload).ToArray() };
        Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(missingBinary, orbit, settings));
    }
}

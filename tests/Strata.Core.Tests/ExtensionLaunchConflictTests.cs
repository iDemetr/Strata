using System;
using System.IO;
using System.Linq;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ExtensionLaunchConflictTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Orbit";
    private const string Exe = Folder + @"\Orbit.exe";
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch;

    // These are fictional observations. No files are opened or created.
    private static CandidateFolder Candidate(params string[] names) =>
        new(Folder, names.Select(name => new CandidateFile(Path.Combine(Folder, name), true)).ToArray());

    private static PathIndexDocument Index(params string[] names) =>
        new(1, [Root], new[] { new IndexEntry(Root, true, Time, Time, false),
                new IndexEntry(Folder, true, Time, Time, false) }
            .Concat(names.Select(name => new IndexEntry(Path.Combine(Folder, name), false, Time, Time, false)))
            .ToArray(), [], Time);

    [Theory]
    [InlineData("extension.vsixmanifest", "Orbit.dll")]
    [InlineData("extension.vsixmanifest", "[Content_Types].xml")]
    public void ExtensionEvidenceWithholdsLaunch(string marker, string companion)
    {
        var entry = ApplicationDiscovery.Recognize(Candidate("Orbit.exe", marker, companion));
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, entry.Status);
        Assert.Equal(DiscoveryUncertainty.CompetingRoles, entry.Uncertainty);
        Assert.Null(entry.MainExecutable);
        var ranking = LaunchRanking.Explain(entry);
        Assert.Null(ranking.RecommendedTarget);
        Assert.Null(ranking.PrincipalProcess);
        Assert.Contains(ranking.Alternatives, a => a.Path == Exe &&
            a.Reasons.Any(r => r.Contains("extension", StringComparison.OrdinalIgnoreCase)));

        var index = Index("Orbit.exe", marker, companion);
        var recommendation = IndexedRecognition.Recommend(index, Folder);
        Assert.Null(recommendation.RecommendedTarget);
        Assert.Null(recommendation.PrincipalProcess);
        Assert.Contains(recommendation.Alternatives, a => a.Path == Exe &&
            a.Reasons.Any(r => r.Contains("extension", StringComparison.OrdinalIgnoreCase)));
        var result = Assert.Single(IndexedRecognition.Build(index), r => r.Path == Folder);
        Assert.Equal(IndexedRecognitionKind.Unresolved, result.Classification);
        Assert.Null(result.MainExecutable);
        Assert.Contains("ExtensionLaunchConflict", result.Reasons);
    }

    [Theory]
    [InlineData("extension.vsixmanifest")]
    [InlineData("Orbit.dll")]
    public void PartialMarkersDoNotSuppressHost(string file)
    {
        var entry = ApplicationDiscovery.Recognize(Candidate("Orbit.exe", file));
        Assert.Equal(Exe, entry.MainExecutable);
        Assert.Equal(Exe, LaunchRanking.Explain(entry).RecommendedTarget);
        Assert.Equal(Exe, IndexedRecognition.Recommend(Index("Orbit.exe", file), Folder).RecommendedTarget);
    }

    [Fact]
    public void ContentTypesAndDllWithoutManifestDoNotSuppressHost()
    {
        var entry = ApplicationDiscovery.Recognize(Candidate("Orbit.exe", "[Content_Types].xml", "Orbit.dll"));
        Assert.Equal(Exe, entry.MainExecutable);
        Assert.Equal(Exe, LaunchRanking.Explain(entry).RecommendedTarget);
        var index = Index("Orbit.exe", "[Content_Types].xml", "Orbit.dll");
        Assert.Equal(Exe, IndexedRecognition.Recommend(index, Folder).RecommendedTarget);
        Assert.NotEqual(IndexedRecognitionKind.Unresolved,
            Assert.Single(IndexedRecognition.Build(index), r => r.Path == Folder).Classification);
    }

    [Fact]
    public void SplitMarkersDoNotSuppressHost()
    {
        var split = new CandidateFolder(Folder, [
            new(Exe, true), new(Folder + @"\extension.vsixmanifest", true),
            new(Folder + @"\Other\Orbit.dll", false)]);
        var entry = ApplicationDiscovery.Recognize(split);
        Assert.Equal(Exe, entry.MainExecutable);
        Assert.Equal(Exe, LaunchRanking.Explain(entry).RecommendedTarget);
        var index = Index("Orbit.exe", "extension.vsixmanifest") with
        {
            Entries = [.. Index("Orbit.exe", "extension.vsixmanifest").Entries,
                new(Folder + @"\Other", true, Time, Time, false),
                new(Folder + @"\Other\Orbit.dll", false, Time, Time, false)]
        };
        Assert.Equal(Exe, IndexedRecognition.Recommend(index, Folder).RecommendedTarget);
    }

    [Fact]
    public void IndependentManagedSidecarsAllowHost()
    {
        var entry = ApplicationDiscovery.Recognize(Candidate("Orbit.exe", "extension.vsixmanifest",
            "Orbit.dll", "Orbit.runtimeconfig.json"));
        Assert.Equal(Exe, entry.MainExecutable);
        Assert.Equal(Exe, LaunchRanking.Explain(entry).RecommendedTarget);
        var index = Index("Orbit.exe", "extension.vsixmanifest", "Orbit.dll", "Orbit.runtimeconfig.json");
        Assert.Equal(Exe, IndexedRecognition.Recommend(index, Folder).RecommendedTarget);
    }
}

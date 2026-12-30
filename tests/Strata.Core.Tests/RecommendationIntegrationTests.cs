using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class RecommendationIntegrationTests
{
    private const string Root = @"Q:\Fiction";
    private const string Suite = Root + @"\Suite";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static PathIndexDocument Index(params string[] files)
    {
        var directories = new HashSet<string> { Root, Suite };
        var entries = new List<IndexEntry>();
        foreach (var file in files)
        {
            var path = Path.Combine(Suite, file);
            entries.Add(new(path, false, Now, Now, false));
            for (var dir = Path.GetDirectoryName(path); dir != null && directories.Add(dir); dir = Path.GetDirectoryName(dir)) { }
        }
        entries.AddRange(directories.Select(d => new IndexEntry(d, true, null, Now, false)));
        return new(1, [Root], entries.ToArray(), [], Now);
    }

    [Fact]
    public void OfflineTieAndExplanationSurviveReversedObservationOrder()
    {
        var index = Index(@"ui\Suite.exe", @"bin\Suite.exe", "SuiteTray.exe");
        var result = IndexedRecognition.Recommend(index, Suite);
        Assert.True(result.Tied);
        Assert.Null(result.RecommendedTarget);
        Assert.Equal(3, result.Alternatives.Length);
        var output = new StringWriter();
        BrowseCommands.PrintRanking(output, result);
        Assert.Contains("unresolved tie", output.ToString());
        Assert.Contains("Principal process hypothesis: none", output.ToString());
        Assert.All(result.Alternatives, option => Assert.Contains(option.Path, output.ToString()));
        Assert.Equal(result.Alternatives.Select(a => a.Path),
            IndexedRecognition.Recommend(index with { Entries = index.Entries.Reverse().ToArray() }, Suite)
                .Alternatives.Select(a => a.Path));
        var split = index with { Roots = [Root, Suite + @"\ui"] };
        Assert.Equal(Suite + @"\bin\Suite.exe", IndexedRecognition.Recommend(split, Suite).RecommendedTarget);
    }

    [Fact]
    public void MissingCoverageAndStaleAlternativesCannotResolveTheChoice()
    {
        var index = Index("Suite.exe", @"bin\x64\Suite.exe");
        Assert.Equal(Suite + @"\Suite.exe", IndexedRecognition.Recommend(index, Suite).RecommendedTarget);
        Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(
            index with { Issues = [new(Suite + @"\ui", "AccessDenied")] }, Suite));
        Assert.Throws<InvalidOperationException>(() => IndexedRecognition.Recommend(
            index with { Entries = index.Entries.Select(e => e.Path.Contains(@"\bin\") ? e with { Stale = true } : e).ToArray() }, Suite));
        Assert.Throws<ArgumentException>(() => IndexedRecognition.Recommend(index, Root + @"\SuiteExtra"));
    }

    [Fact]
    public void DuplicateArchitectureChildAndPlatformOnlyEvidenceRemainVisible()
    {
        var index = Index("Suite.exe", @"win-x64\Suite.exe", @"Other\steam_api64.dll");
        var child = IndexedRecognition.Recommend(index, Suite + @"\win-x64");
        Assert.Equal(ExecutableRole.PossibleComponent, Assert.Single(child.Alternatives).Role);
        Assert.Null(child.RecommendedTarget);
        var hint = Assert.Single(IndexedRecognition.Build(index), r => r.Path == Suite + @"\Other");
        Assert.Contains("PlatformApiOnlyHint", hint.Reasons);
        Assert.DoesNotContain("IndependentProductMarker", hint.Reasons);
        Assert.Null(hint.MainExecutable);
    }

    [Fact]
    public void MetadataIsAttributedPerFileAndDoesNotBreakATie()
    {
        var entry = ApplicationDiscovery.Recognize(new(Suite,
            [new(Suite + @"\Suite64.exe", true), new(Suite + @"\Suite86.exe", true),
             new(Suite + @"\Suite64.exe.manifest", true), new(Suite + @"\Other.exe.manifest", true)]));
        var result = ExecutableMetadata.ExplainWithVersions(entry, path =>
            path.EndsWith("64.exe", StringComparison.Ordinal)
                ? new("Suite", "Acme\nTools", "Different.exe", "1.0", "1")
                : throw new UnauthorizedAccessException());
        Assert.True(result.Tied);
        Assert.Null(result.RecommendedTarget);
        var first = string.Join(" ", result.Alternatives[0].Reasons);
        Assert.Contains("Suite64.exe.manifest", first);
        Assert.DoesNotContain("Other.exe.manifest", first);
        Assert.Contains("Acme Tools", first);
        Assert.Contains("product matches folder", first);
        Assert.Contains("original filename differs", first);
        Assert.Contains("PE version resource unavailable.", result.Alternatives[1].Reasons);
        Assert.DoesNotContain(result.Alternatives[1].Reasons, r => r.Contains("manifest"));
    }

    [Fact]
    public void CliShowsDisputesAndRequiresExplicitConfirmation()
    {
        var row = new InstallationRelationship(Guid.NewGuid(), Guid.NewGuid(), RelationshipKind.Uses,
            "manifest", "requires engine", Now, RelationshipStatus.Confirmed, 3) { IsContested = true };
        var output = new StringWriter();
        HistoryCommands.PrintRelationship(output, row);
        Assert.Contains($"{row.FromId} -> {row.ToId} | Uses | Confirmed (contested)", output.ToString());
        Assert.Contains("manifest | requires engine", output.ToString());
        Assert.Throws<ArgumentException>(() => PassportCommands.Run(["passport", "relate", "unused",
            row.FromId.ToString(), row.ToId.ToString(), "Uses", row.Source, row.Evidence]));
    }
}

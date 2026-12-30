using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedRecognitionTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    // The paths are fictional values. This builder never opens or enumerates them.
    private sealed class Model
    {
        public readonly string Root = @"Q:\Fiction";
        private readonly Dictionary<string, IndexEntry> entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<IndexIssue> issues = [];

        public Model() => Directory(Root);

        public string Directory(string path, bool stale = false)
        {
            if (!string.Equals(path, Root, StringComparison.OrdinalIgnoreCase))
                Directory(Path.GetDirectoryName(path)!);
            entries[path] = new(path, true, null, Now, stale);
            return path;
        }

        public void File(string folder, string name, bool stale = false)
        {
            var path = Path.Combine(folder, name);
            entries[path] = new(path, false, Now, Now, stale, 10);
        }

        public void Denied(string folder) => issues.Add(new(folder, "AccessDenied"));
        public PathIndexDocument Snapshot() => new(1, [Root], entries.Values.ToArray(), issues.ToArray(), Now);
    }

    [Fact]
    public void DeepMarkersAndCompetingExecutablesRemainDistinctFromNameHints()
    {
        var m = new Model();
        var deep = m.Root;
        for (var n = 0; n < 14; n++) deep = Path.Combine(deep, "level" + n);
        var game = m.Directory(Path.Combine(deep, "Orbit"));
        m.File(game, "Orbit.exe");
        m.File(game, "UnityPlayer.dll");
        var installed = m.Directory(Path.Combine(deep, "Vector"));
        m.File(installed, "Vector.exe");
        m.File(installed, "unins000.exe");
        var maintenance = m.Directory(Path.Combine(deep, "Maintenance"));
        m.File(maintenance, "unins000.exe");
        m.File(maintenance, "Updater.exe");
        var nested = m.Directory(Path.Combine(installed, "Bundle"));
        m.File(nested, "Editor.exe");
        m.File(nested, "Viewer.exe");
        var nameOnly = m.Directory(Path.Combine(deep, "DeepTool"));
        m.File(nameOnly, "DeepTool.exe");
        var mystery = m.Directory(Path.Combine(deep, "Mystery"));
        m.File(mystery, "Mystery.exe");

        var results = IndexedRecognition.Build(m.Snapshot());
        var byPath = results.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, byPath[game].Classification);
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, byPath[installed].Classification);
        Assert.NotEqual(IndexedRecognitionKind.ProductCandidate, byPath[maintenance].Classification);
        Assert.Null(byPath[maintenance].MainExecutable);
        Assert.Null(byPath[nested].MainExecutable);
        Assert.Equal(nameof(DiscoveryUncertainty.MultipleLaunchTargets), byPath[nested].Uncertainty);
        Assert.Equal(2, byPath[nested].Executables.Length);
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, byPath[nameOnly].Classification);
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, byPath[mystery].Classification);
        Assert.Equal(byPath[nameOnly].Classification, byPath[mystery].Classification);
        Assert.Equal(nameof(DiscoveryStatus.InsufficientEvidence), byPath[nameOnly].Status);
        Assert.Equal(nameof(DiscoveryStatus.InsufficientEvidence), byPath[mystery].Status);
        Assert.Contains("FolderNameMatch", byPath[nameOnly].Reasons);
        Assert.Contains("AncestorExecutable", byPath[nested].Reasons);
    }

    [Fact]
    public void CatalogCopiesAndIncompleteEvidenceStaySeparate()
    {
        var m = new Model();
        var a = m.Directory(Path.Combine(m.Root, "copy-a", "InkPad"));
        var b = m.Directory(Path.Combine(m.Root, "copy-b", "InkPad"));
        var shared = m.Directory(Path.Combine(m.Root, "shared"));
        var stale = m.Directory(Path.Combine(m.Root, "offline"), true);
        var denied = m.Directory(Path.Combine(m.Root, "denied"));
        m.File(a, "InkPad.exe");
        m.File(b, "InkPad.exe");
        m.File(stale, "Old.exe", true);
        m.File(denied, "Partial.exe");
        m.Denied(denied);
        var index = m.Snapshot();
        var results = IndexedRecognition.Build(index).ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        Assert.True(results[stale].Stale);
        Assert.True(results[denied].Incomplete);
        var aid = Guid.NewGuid().ToString("N");
        var bid = Guid.NewGuid().ToString("N");
        InstallationObservation Copy(string id, string path) =>
            new(id, "InkPad", "Application", [path], [])
            {
                CatalogId = id, PhysicalPath = path, MainExecutable = Path.Combine(path, "InkPad.exe"),
                Folders = [new(shared, "Shared")]
            };
        var review = DirectoryReview.Build(index, [Copy(aid, a), Copy(bid, b)], Now);
        var row = Assert.Single(review.Directories, d => d.Path == shared);
        Assert.Contains("Shared", row.Reasons);
        Assert.Equal(2, row.Matches.Count(m => m.Kind == "ExplicitFolder"));
        Assert.Contains(row.Matches, m => m.InstallationId == aid && m.Kind == "ExplicitFolder");
        Assert.Contains(row.Matches, m => m.InstallationId == bid && m.Kind == "ExplicitFolder");
        Assert.Equal(2, review.Installations.Count(i => i.Confirmed));
        Assert.Contains("IndexedRecognitionStale", Assert.Single(review.Directories, d => d.Path == stale).Reasons);
        Assert.Contains("IndexedRecognitionIncomplete", Assert.Single(review.Directories, d => d.Path == denied).Reasons);
    }

    [Fact]
    public void OverlappingRootsStopAncestorEvidenceAtTheSelectedBoundary()
    {
        var m = new Model();
        var outer = m.Directory(Path.Combine(m.Root, "Outer"));
        var inner = m.Directory(Path.Combine(outer, "Inner"));
        var child = m.Directory(Path.Combine(inner, "Child"));
        var plain = m.Directory(Path.Combine(m.Root, "Plain"));
        m.File(outer, "Outer.exe");
        m.File(inner, "Inner.exe");
        m.File(inner, "unins000.exe");
        m.File(child, "Child.exe");
        m.File(plain, "Plain.exe");
        var index = m.Snapshot() with { Roots = [m.Root, inner] };

        var results = IndexedRecognition.Build(index).ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("AncestorExecutable", results[inner].Reasons);
        Assert.Contains("AncestorExecutable", results[child].Reasons);
        Assert.Contains("IndependentProductMarker", results[inner].Reasons);
        Assert.DoesNotContain("IndependentProductMarker", results[plain].Reasons);

        var review = DirectoryReview.Build(index);
        var marked = DirectoryReview.Query(review, "", null, false, "IndependentProductMarker");
        Assert.Equal(inner, Assert.Single(marked).Path);
    }
}

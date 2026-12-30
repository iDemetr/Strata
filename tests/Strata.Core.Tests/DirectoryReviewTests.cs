using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DirectoryReviewTests
{
    [Fact]
    public void ReviewSeparatesExplicitScopesHintsAndIncompleteCoverage()
    {
        // All paths below are lexical data. No source path is opened.
        var root = Path.GetFullPath("fictional-review");
        var a = Path.Combine(root, "InkPad");
        var b = Path.Combine(root, "Other");
        var shared = Path.Combine(root, "shared");
        var nested = Path.Combine(a, "tools");
        var misleading = Path.Combine(root, "archive", "InkPad");
        var unknown = Path.Combine(root, "unknown");
        var tentative = Path.Combine(root, "tentative");
        var offline = Path.Combine(root, "offline");
        var outside = Path.Combine(Path.GetDirectoryName(root)!, "outside-saves");
        var now = DateTimeOffset.UnixEpoch;
        var dirs = new[] { root, a, b, shared, nested, misleading, unknown, tentative };
        var entries = dirs.Select(p => new IndexEntry(p, true, null, now, p == unknown))
            .Concat([new IndexEntry(Path.Combine(nested, "helper.exe"), false, null, now, false),
                new IndexEntry(Path.Combine(unknown, "one.exe"), false, null, now, true),
                new IndexEntry(Path.Combine(unknown, "two.exe"), false, null, now, true)]).ToArray();
        var index = new PathIndexDocument(1, [root], entries, [new(offline, "DirectoryUnavailable")], now);
        var aid = Guid.NewGuid().ToString("N");
        var bid = Guid.NewGuid().ToString("N");
        var tid = Guid.NewGuid().ToString("N");
        InstallationObservation Owner(string id, string name, string path, bool confirmed) =>
            new(id, name, "Application", [path], [])
            {
                PhysicalPath = path, CatalogId = confirmed ? id : null,
                MainExecutable = Path.Combine(path, "main.exe"),
                Folders = confirmed ? id == aid ? [new(shared, "Saves"), new(outside, "Settings")] : [new(shared, "Saves")] : []
            };
        var review = DirectoryReview.Build(index, [Owner(aid, "InkPad", a, true),
            Owner(bid, "Other", b, true), Owner(tid, "Tentative", tentative, false)], now);
        ReviewDirectory Row(string path) => Assert.Single(review.Directories, d => d.Path == path);
        Assert.Contains("Shared", Row(shared).Reasons);
        Assert.Equal(2, Row(shared).Matches.Count(m => m.Kind == "ExplicitFolder"));
        Assert.Contains("NestedExecutable", Row(nested).Reasons);
        Assert.Contains("Unknown", Row(misleading).Reasons);
        Assert.Contains(Row(misleading).Matches, m => m.Kind == "NameHint" && m.InstallationId == aid);
        Assert.Contains("Stale", Row(unknown).Reasons);
        Assert.Contains("AmbiguousExecutable", Row(unknown).Reasons);
        Assert.Contains("Unobserved", Row(offline).Reasons);
        Assert.Contains("CoverageIssue", Row(offline).Reasons);
        Assert.Contains("TentativeInstallationScope", Row(tentative).Reasons);
        Assert.Contains("ExecutableNotIndexed", Row(a).Reasons);
        Assert.Contains(Path.Combine(a, "main.exe"), Row(a).Evidence);
        Assert.Contains("ScopeNotIndexed", Row(outside).Reasons);
        Assert.Contains(DirectoryReview.Query(review, "outside-saves", aid, true, "ScopeNotIndexed"), d => d.Path == outside);
        Assert.False(review.Installations.Single(i => i.Id == tid).Confirmed);
        Assert.Contains(DirectoryReview.Query(review, "", null, true, "Shared"), d => d.Path == shared);
        Assert.DoesNotContain(DirectoryReview.Query(review, "", aid, true, null), d => d.Path == b);
        Assert.Equal(dirs.Length + 2, review.Statistics.Directories);
    }

    [Fact]
    public void ReviewAndCommandsUseSavedEvidenceAndRefuseUnrelatedOutput()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.DirectoryAt("saves");
        fixture.Write("apps/InkPad/InkPad.exe", Encoding.UTF8.GetBytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var index = fixture.FileAt("index.json");
        var review = fixture.FileAt("review.json");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CatalogStore.LinkFolder(catalog, entry.Id, fixture.PathFor("saves"), "Saves");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var now = DateTimeOffset.UtcNow;
        var root = fixture.PathFor("apps");
        var path = fixture.PathFor("apps/InkPad");
        var saves = fixture.PathFor("saves");
        PathIndex.Save(index, new(1, [root, saves],
            [new(root, true, null, now, false), new(path, true, null, now, false),
                new(saves, true, null, now, false)], [], now));
        Assert.True(IndexCommands.Run(["index", "review", "build", review, index, "--history", history]));
        var saved = DirectoryReview.Load(review);
        Assert.NotNull(saved.CatalogCapturedUtc);
        Assert.Contains(saved.Directories, d => d.Path == saves && d.Matches.Any(m => m.InstallationId == entry.Id.ToString("N")
            && m.Kind == "ExplicitFolder"));
        var before = File.ReadAllBytes(review);
        Assert.True(IndexCommands.Run(["index", "review", "query", review, "saves", "--unresolved", "--reason", "ExplicitFolder"]) );
        Assert.True(IndexCommands.Run(["index", "review", "owners", review]));
        Assert.True(IndexCommands.Run(["index", "review", "status", review]));
        Assert.Throws<ArgumentException>(() => IndexCommands.Run(["index", "review", "query", review, "", "--installation", "bad"]));
        Assert.Equal(before, File.ReadAllBytes(review));
        var foreign = fixture.FileAt("foreign.json");
        fixture.Write("foreign.json", Encoding.UTF8.GetBytes("{\"other\":true}"));
        var foreignBytes = File.ReadAllBytes(foreign);
        Assert.Throws<InvalidDataException>(() => DirectoryReview.Save(foreign, saved));
        Assert.Equal(foreignBytes, File.ReadAllBytes(foreign));
    }

    [Fact]
    public void ApplyCommandUpdatesOnlyTheSavedIndexAndRejectsAnInvalidBatch()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("games");
        var root = fixture.PathFor("games");
        var index = fixture.FileAt("index.json");
        PathIndex.Refresh(index, [root]);
        var created = Path.Combine(root, "slot.sav");
        var renamed = Path.Combine(root, "renamed.sav");
        var now = DateTimeOffset.UtcNow;
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var batch = new object[]
        {
            new { kind = "create", path = created, node = new { path = created, isDirectory = false, lastWriteUtc = now, sizeBytes = 10 }, destination = (string?)null },
            new { kind = "move", path = created, node = (object?)null, destination = renamed }
        };
        fixture.Write("events.json", JsonSerializer.SerializeToUtf8Bytes(batch, options));
        Assert.True(IndexCommands.Run(["index", "apply", index, fixture.PathFor("events.json")]));
        Assert.Single(PathIndex.Search(PathIndex.Load(index), "renamed.sav"));
        Assert.False(File.Exists(fixture.PathFor("games/renamed.sav")));
        var delete = new[] { new { kind = "delete", path = renamed } };
        fixture.Write("delete.json", JsonSerializer.SerializeToUtf8Bytes(delete, options));
        Assert.True(IndexCommands.Run(["index", "apply", index, fixture.PathFor("delete.json")]));
        Assert.Empty(PathIndex.Search(PathIndex.Load(index), "renamed.sav"));
        var before = File.ReadAllBytes(index);
        // A valid first operation followed by an invalid deletion must not be persisted.
        var invalidJson = JsonSerializer.SerializeToUtf8Bytes(new object[]
        {
            new { kind = "create", path = created, node = new { path = created, isDirectory = false } },
            new { kind = "delete", path = Path.Combine(root, "missing.sav") }
        }, options);
        fixture.Write("invalid.json", invalidJson);
        Assert.Throws<InvalidOperationException>(() => IndexCommands.Run(["index", "apply", index, fixture.PathFor("invalid.json")]));
        Assert.Equal(before, File.ReadAllBytes(index));
    }
}

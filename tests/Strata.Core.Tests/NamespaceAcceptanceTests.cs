using System.Text.Json;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class NamespaceAcceptanceTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string A = @"Q:\Fiction";
    private const string B = @"R:\Fiction";
    private static string At(string root, params string[] parts) => Path.Combine([root, .. parts]);

    // The adapters return only in-memory observations. No indexed path is opened.
    private sealed class Namespace : IPathIndexSource, IVolumeTopologySource
    {
        private readonly Dictionary<string, IndexNode> nodes = new(StringComparer.OrdinalIgnoreCase);
        public Namespace()
        {
            Folder(A);
            Folder(B);
        }
        public void Folder(string path)
        {
            if (nodes.ContainsKey(path)) return;
            if (path != A && path != B) Folder(Path.GetDirectoryName(path)!);
            nodes.Add(path, new(path, true, null));
        }
        public void File(string folder, string name, long? size)
        {
            Folder(folder);
            var path = At(folder, name);
            nodes.Add(path, new(path, false, Time, SizeBytes: size));
        }
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => nodes.Values
            .Where(n => StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(n.Path), path))
            .OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
            new([new("volume-a", [A]), new("volume-b", [B])], []);
    }

    [Fact]
    public void TwoVolumeEvidenceSurvivesIndexUpdatesAndInterruptedContinuity()
    {
        using var fixture = new ConfinedFixture();
        var db = fixture.FileAt("index.sqlite");
        var source = new Namespace();
        var portable = At(A, "Portable", "Ink");
        var installed = At(A, "Loose", "Sketch");
        var game = At(B, "steamapps", "common", "Star");
        var shared = At(B, "Tools", "Shared");
        var missed = At(B, "Portable", "Unlisted");
        var archive = At(A, "Portable", "InkArchive");
        var saves = At(B, "Data", "Saves");
        var slot = At(saves, "slot.bin");
        var personal = At(B, "Documents", "notes.docx");
        var steam = At(B, "steamapps", "appmanifest_42.acf");
        var manifest = At(installed, "AppxManifest.xml");
        source.File(portable, "Ink.exe", 12);
        source.File(portable, "Ink.dll", 4);
        source.File(portable, "Ink.runtimeconfig.json", 3);
        source.File(installed, "Sketch.exe", 12);
        source.File(installed, "AppxManifest.xml", 8);
        source.File(game, "Star.exe", 12);
        source.File(At(B, "steamapps"), "appmanifest_42.acf", 8);
        source.File(shared, "Helper.exe", 2);
        source.File(missed, "Unlisted.exe", 5);
        source.File(archive, "Ink.exe", 4);
        source.File(saves, "slot.bin", 9);
        source.File(At(B, "Data"), "unknown.dat", null);
        source.File(At(B, "Documents"), "notes.docx", 20);
        source.File(At(B, "Data"), "mystery.dat", 14);

        var index = PathIndex.BuildAllVolumes(source, source, now: Time);
        Assert.Equal(2, index.Topology!.Volumes.Length);
        const string key = @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";
        UnconventionalSource Registry(string name, string folder, DateTimeOffset? at = null) =>
            new(UnconventionalSourceKind.Registry, key + name,
                JsonSerializer.Serialize(new { DisplayName = name, InstallLocation = folder }), at ?? Time, null);
        UnconventionalSource[] evidence =
        [
            Registry("Ink", portable),
            new(UnconventionalSourceKind.ApplicationManifest, manifest,
                "<Package><Identity Name='Sketch'/></Package>", Time, Time),
            new(UnconventionalSourceKind.SteamManifest, steam,
                """ "AppState" { "appid" "42" "name" "Star" "installdir" "Star" } """, Time, Time),
            Registry("ToolA", shared), Registry("ToolB", shared),
            Registry("OldInk", archive, Time.AddDays(-1))
        ];
        index = PathIndex.ConfigureJournal(index, [saves], TimeSpan.FromDays(2), Time);
        PathIndex.Save(db, index);
        var discovery = UnconventionalEvidence.Evaluate(PathIndex.LoadCorroboration(db), evidence, true);
        var accepted = discovery.Candidates.Where(c => c.State == UnconventionalState.Observed &&
            c.Conflicts.Length == 0).Select(c => c.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var truth = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { portable, installed, game, missed };
        Assert.Equal(3, accepted.Intersect(truth, StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(accepted.Except(truth, StringComparer.OrdinalIgnoreCase));
        Assert.Equal(missed, Assert.Single(truth.Except(accepted, StringComparer.OrdinalIgnoreCase)));
        Assert.Equal(2, discovery.Candidates.Count(c => c.Conflicts.Length > 0));
        Assert.Contains(discovery.Candidates, c => c.Name == "OldInk" && c.State == UnconventionalState.Invalidated);
        Assert.Contains(discovery.Executables, e => e.Path == At(missed, "Unlisted.exe"));
        Assert.Equal(At(portable, "Ink.exe"),
            Assert.Single(IndexedRecognition.Build(index), r => r.Path == portable).MainExecutable);
        var page = PathIndex.ScopedPage(db, saves, limit: 1);
        Assert.True(page.ScopeObserved);
        Assert.True(page.Truncated);
        Assert.Equal(JsonSerializer.Serialize(PathIndex.ScopedPage(index, saves, limit: 1)),
            JsonSerializer.Serialize(page));
        var created = At(saves, "extra.dat");
        var outside = At(B, "Data", "outside.dat");
        var events = fixture.FileAt("events.json");
        fixture.Write("events.json", JsonSerializer.SerializeToUtf8Bytes(new object[]
        {
            new { kind = "create", path = created, node = new { path = created, isDirectory = false, sizeBytes = 6 } },
            new { kind = "create", path = outside, node = new { path = outside, isDirectory = false, sizeBytes = 2 } }
        }));
        Assert.Equal(2, PathIndex.ApplyFileSummary(db, events).AppliedChanges);
        var updated = PathIndex.Load(db);
        Assert.Contains(updated.Entries, e => e.Path == outside);
        Assert.Equal(created, Assert.Single(PathIndex.ReadJournal(updated)).Path);
        var unknownReport = PathIndex.UnknownStorage(db, At(B, "Data"), 1);
        Assert.Equal(JsonSerializer.Serialize(PathIndex.UnknownStorage(updated, At(B, "Data"), 1)),
            JsonSerializer.Serialize(unknownReport));
        Assert.Equal(At(B, "Data"), Assert.Single(unknownReport.Buckets).Path);
        Assert.Equal(16L, unknownReport.Totals.Fresh.KnownBytes);
        Assert.Equal(1, unknownReport.Totals.Fresh.UnknownSizeFiles);

        ProductDataInstallation[] apps =
        [
            new("star-copy", "star", At(game, "Star.exe"), 12, Time),
            new("ink-copy", "ink", At(portable, "Ink.exe"), 12, Time)
        ];
        ProductDataLink Link(string path, string id, string kind) =>
            new(path, id, kind, "Operator", Time, B, "Asserted");
        var product = new ProductDataEvidence(apps,
            [Link(slot, "star-copy", "Ownership"), Link(personal, "star-copy", "Usage"),
             Link(personal, "ink-copy", "Usage")],
            [new("star-copy", saves, ".bin", "Save", "Manifest", Time)]);
        var save = ProductData.Query(db, slot, product);
        Assert.Equal("CandidateOnly", Assert.Single(save.RuleAssessments).Status);
        Assert.Equal("CandidateOnly", Assert.Single(save.Ownership).Assessment);
        Assert.True(save.PersonalProtection);
        Assert.Equal("None", save.ActionAuthorization);
        var document = ProductData.Query(db, personal, product);
        Assert.True(document.PersonalProtection);
        Assert.True(document.MixedOrUncertain);
        Assert.Empty(document.Ownership);
        Assert.Equal(2, document.Usage.Length);
        Assert.Equal("None", document.ActionAuthorization);
        var conflict = ProductData.Query(db, slot, product with
        {
            Links = [Link(slot, "star-copy", "Ownership"),
                new(slot, "ink-copy", "Ownership", "Operator", Time, B, "Conflicting")]
        });
        Assert.True(conflict.MixedOrUncertain);
        Assert.Equal(2, conflict.Ownership.Length);
        Assert.Equal("None", conflict.ActionAuthorization);

        var start = updated.RefreshedUtc;
        var listing = updated.Entries.Where(e => e.Path == B || e.Path.StartsWith(B + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase)).Select(e => new IndexNode(e.Path, e.IsDirectory,
                e.LastWriteUtc, SizeBytes: e.SizeBytes)).ToArray();
        var offline = PathIndex.ReplayContinuity(updated, B,
            [new(B, "volume-b", start, ContinuityKind.Listing, listing),
             new(B, "volume-b", start.AddMinutes(1), ContinuityKind.Unavailable)], start.AddMinutes(2));
        Assert.Equal("Unavailable", Assert.Single(offline.Scopes).Availability);
        Assert.Contains(offline.Gaps, g => g.Reason == "SourceUnavailable");
        Assert.All(offline.Projection.Entries.Where(e => e.Path.StartsWith(B, StringComparison.OrdinalIgnoreCase)),
            e => Assert.True(e.Stale));
        Assert.All(offline.Projection.Entries.Where(e => e.Path.StartsWith(A, StringComparison.OrdinalIgnoreCase)),
            e => Assert.False(e.Stale));
        Assert.Equal("None", ProductData.Build(slot, product, offline.Projection.Entries,
            offline.Projection.RefreshedUtc, [B]).ActionAuthorization);
        var replacement = At(B, "Data", "observed.dat");
        var changedListing = listing.Where(n => n.Path != outside)
            .Append(new IndexNode(replacement, false, start.AddMinutes(3), SizeBytes: 7)).ToArray();
        var reconnected = PathIndex.ReplayContinuity(updated, B,
            [new(B, "volume-b", start, ContinuityKind.Listing, listing),
             new(B, "volume-b", start.AddMinutes(1), ContinuityKind.ChangesLost),
             new(B, "volume-b", start.AddMinutes(3), ContinuityKind.Listing, changedListing)], start.AddMinutes(3));
        Assert.Equal("Available", Assert.Single(reconnected.Scopes).Availability);
        Assert.Contains(reconnected.Gaps, g => g.Reason == "ChangesLost");
        Assert.All(reconnected.Projection.Entries.Where(e => e.Path.StartsWith(B, StringComparison.OrdinalIgnoreCase)), e => Assert.False(e.Stale));
        Assert.DoesNotContain(reconnected.Projection.Entries, e => e.Path == outside);
        Assert.Contains(reconnected.Projection.Entries, e => e.Path == replacement && !e.Stale);
        Assert.Equal(created, Assert.Single(reconnected.RetainedJournal).Path);
        Assert.Contains(PathIndex.Load(db).Entries, e => e.Path == outside);
        Assert.DoesNotContain(PathIndex.Load(db).Entries, e => e.Path == replacement);
        Assert.Throws<ArgumentException>(() => PathIndex.ReplayContinuity(updated, B,
            [new(B, "volume-a", start, ContinuityKind.Listing, listing)], start));
        Assert.Throws<InvalidOperationException>(() => PathIndex.ReplayContinuity(updated, B,
            [new(B, "volume-b", start, ContinuityKind.Listing, listing),
             new(B, "volume-b", start.AddMinutes(1), ContinuityKind.ChangesLost),
             new(B, "volume-b", start.AddMinutes(2), ContinuityKind.ChangesCollected,
                 Changes: [new(IndexChangeKind.Delete, slot)], SinceUtc: start)], start.AddMinutes(2)));
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CORE.History;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedContinuityTests
{
    private static InstallationObservation Observation(string path, string executable, long size,
        params string[] aliases) => new("", "InkPad", "Application", [path, .. aliases],
            [new(executable, size, 123)]) { PhysicalPath = path };

    [Fact]
    public void UniqueMetadataMoveAndReplacementRemainTentativeAcrossRoots()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("first");
        fixture.DirectoryAt("second");
        var first = fixture.PathFor("first");
        var second = fixture.PathFor("second");
        var originalPath = fixture.PathFor("first/InkPad");
        var movedPath = fixture.PathFor("second/InkStudio");
        var history = fixture.FileAt("history.json");
        var roots = new[] { first, second };

        var initial = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([Observation(originalPath, "InkPad.exe", 10)], new()));
        var original = Assert.Single(initial.Installations);
        var moved = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([Observation(movedPath, "InkPad.exe", 10), Observation(originalPath, "Other.exe", 20)], new()));
        var continuation = moved.Installations.Single(i => i.PhysicalPath == movedPath);
        var replacement = moved.Installations.Single(i => i.PhysicalPath == originalPath);
        Assert.Equal(original.Id, continuation.Id);
        Assert.NotEqual(original.Id, replacement.Id);
        Assert.Contains(moved.IdentityChanges, c => c.Kind == "PossibleMoveOrRename");
        Assert.Contains(moved.IdentityChanges, c => c.Kind == "PossibleReplacement");
        Assert.All(moved.Installations, i =>
        {
            Assert.Null(i.CatalogId);
            Assert.Empty(i.Folders);
        });
        var timeline = CollectionHistory.Installations(history);
        var row = timeline.Single(i => i.Id == original.Id);
        Assert.Equal("Observed", row.State);
        Assert.True(row.IdentityUncertain);
        Assert.Equal(movedPath, row.LastPath);
        Assert.True(row.FirstSeenUtc <= row.LastSeenUtc);
        Assert.Empty(CollectionHistory.FolderAssociations(fixture.PathFor("saves"), history));
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.RecordConfirmedUninstall(
            history, original.Id, DateTimeOffset.UtcNow, "fictional operator"));
        var passport = CollectionHistory.ListPassports(history).Single(p => p.ObservationId == replacement.Id);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.AddPassportAssociation(
            history, passport.Id, "Shortcut", "fictional shortcut", "operator", true));
    }

    [Fact]
    public void AliasChurnAndUnresolvedReconnectDoNotInventMoveOrUninstall()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("first");
        fixture.DirectoryAt("second");
        var roots = new[] { fixture.PathFor("first"), fixture.PathFor("second") };
        var physical = fixture.PathFor("first/InkPad");
        var alias = fixture.PathFor("second/InkAlias");
        var history = fixture.FileAt("history.json");

        // Alias is observation data only. No link is created or followed.
        var initial = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([Observation(physical, "InkPad.exe", 10, alias)], new()));
        var id = Assert.Single(initial.Installations).Id;
        var noAlias = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([Observation(physical, "InkPad.exe", 10)], new()));
        Assert.Equal(id, Assert.Single(noAlias.Installations).Id);
        Assert.DoesNotContain(noAlias.IdentityChanges, c => c.Kind == "PossibleMoveOrRename");

        var unresolved = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([], new HashSet<string>(StringComparer.OrdinalIgnoreCase) { physical }));
        Assert.Empty(unresolved.Missing);
        Assert.Equal("Unresolved", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.RecordConfirmedUninstall(
            history, id, DateTimeOffset.UtcNow, "fictional operator"));

        var restored = CollectionHistory.UpdateRootsForTest(roots, history, _ =>
            ([Observation(physical, "InkPad.exe", 10, alias)], new()));
        Assert.Equal(id, Assert.Single(restored.Installations).Id);
        Assert.DoesNotContain(restored.IdentityChanges, c => c.Kind == "PossibleMoveOrRename");
        Assert.Equal("Observed", CollectionHistory.Installations(history).Single(i => i.Id == id).State);

        CollectionHistory.UpdateRootsForTest(roots, history, _ => ([], new()));
        Assert.Equal("NotObserved", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
        Assert.Empty(CollectionHistory.UninstallEvidence(history));
        CollectionHistory.RecordConfirmedUninstall(history, id, DateTimeOffset.UtcNow, "fictional operator");
        Assert.Equal("ConfirmedUninstall", CollectionHistory.Installations(history).Single(i => i.Id == id).State);
    }

    [Fact]
    public void ProductsOnlyVersionOneRemainsReadableAfterUpdate()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        var root = fixture.PathFor("apps");
        var path = fixture.PathFor("apps/InkPad");
        var legacy = new
        {
            Version = 1,
            Root = root,
            Snapshots = new[] { new { CapturedAtUtc = DateTimeOffset.UnixEpoch, Products = new[] { path } } }
        };
        fixture.Write("history.json", Encoding.UTF8.GetBytes(JsonSerializer.Serialize(legacy)));
        var history = fixture.PathFor("history.json");
        var result = CollectionHistory.UpdateRootsForTest([root], history, _ =>
            ([Observation(path, "InkPad.exe", 10)], new()));
        Assert.Equal(2, result.SnapshotCount);
        Assert.Equal(path, Assert.Single(result.Unchanged));
        var row = Assert.Single(CollectionHistory.Installations(history));
        Assert.True(row.IdentityUncertain);
        Assert.Empty(CollectionHistory.FolderAssociations(fixture.PathFor("saves"), history));
        Assert.Empty(CollectionHistory.UninstallEvidence(history));
    }
}

using System.Text;
using System.IO;
using System.Linq;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SharedProductCatalogTests
{
    [Fact]
    public void ConflictingAlternateTargetsDoNotSuppressAnIndependentCopyInTheSameFolder()
    {
        const string folder = @"Q:\Fiction\Suite";
        const string nested = @"Q:\Fiction\Suite\bin";
        const string data = @"Q:\Fiction\Data";
        var hash = new string('A', 64);
        var first = new CatalogEntry(Guid.NewGuid(), folder, "Editor.exe", hash, "Editor", null, null, [], false, false)
        {
            Targets = [new(@"bin\Shared.exe", hash)],
            Folders = [new(data, "Editor settings")]
        };
        var second = new CatalogEntry(Guid.NewGuid(), nested, "Shared.exe", hash, "Other", null, null, [], false, false);
        var independent = new CatalogEntry(Guid.NewGuid(), folder, "Player.exe", hash, "Player", null, null, [], false, false)
        {
            Folders = [new(data, "Player settings")]
        };
        InstallationObservation Observe(string path, string exe) => new(Guid.NewGuid().ToString("N"),
            "Observed", "Application", [path], [])
        {
            PhysicalPath = path, MainExecutable = Path.Combine(path, exe)
        };
        var rows = CollectionHistory.BindCatalog([Observe(folder, "Editor.exe"), Observe(nested, "Shared.exe")],
            [first, second, independent], [], []);
        var confirmed = Assert.Single(rows, r => r.CatalogId != null);
        Assert.Equal(independent.Id.ToString("N"), confirmed.CatalogId);
        Assert.Equal("Player settings", Assert.Single(confirmed.Folders).Role);
        var unresolved = rows.Where(r => r.CatalogId == null).ToArray();
        Assert.Equal(2, unresolved.Length);
        Assert.All(unresolved, r =>
        {
            Assert.True(r.PassportIdentityAmbiguous);
            Assert.Null(r.MainExecutable);
            Assert.Empty(r.Folders);
            Assert.Empty(r.RegisteredEntryPoints);
        });
    }

    [Fact]
    public void DiscoveryRetainsCompetingEntrypointsAndSeparatesMaintenanceEvidence()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Shared");
        foreach (var name in new[] { "Editor.exe", "Editor.dll", "Editor.runtimeconfig.json",
                     "Player.exe", "Player.dll", "Player.runtimeconfig.json", "setup.exe" })
            fixture.Write("apps/Shared/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        var result = ApplicationDiscovery.Browse([fixture.PathFor("apps")]);
        var entry = Assert.Single(result.Entries, e => e.Path == fixture.PathFor("apps/Shared"));
        var editor = Assert.Single(entry.ProductHypotheses, h => Path.GetFileName(h.EntryPoint) == "Editor.exe");
        var player = Assert.Single(entry.ProductHypotheses, h => Path.GetFileName(h.EntryPoint) == "Player.exe");
        var setup = Assert.Single(entry.ProductHypotheses, h => Path.GetFileName(h.EntryPoint) == "setup.exe");
        Assert.Equal(ExecutableRole.PossibleProduct, editor.Role);
        Assert.Equal(ExecutableRole.PossibleProduct, player.Role);
        Assert.Equal(ExecutableRole.Maintenance, setup.Role);
        Assert.Contains(editor.Evidence, e => e.Contains("managed assembly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(player.Evidence, e => e.Contains("managed assembly", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(setup.Evidence, e => e.Contains("managed assembly", StringComparison.OrdinalIgnoreCase));
        Assert.Null(entry.MainExecutable);
    }

    [Fact]
    public void SharedFolderKeepsChoicesAndTargetsBoundToExplicitCopies()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Shared");
        fixture.DirectoryAt("data");
        fixture.DirectoryAt("holding");
        void Write(string name) => fixture.Write("apps/Shared/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        Write("Editor.exe");
        Write("EditorAlt.exe");
        Write("Player.exe");
        Write("setup.exe");
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var folder = fixture.PathFor("apps/Shared");
        var data = fixture.PathFor("data");
        var roots = new[] { fixture.PathFor("apps"), fixture.PathFor("holding") };
        CatalogStore.Initialize(catalog);
        var editor = CatalogStore.Add(catalog, folder, "Editor.exe", "Editor");
        var player = CatalogStore.Add(catalog, folder, "Player.exe", "Player");
        Assert.NotEqual(editor.Id, player.Id);
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Add(catalog, folder, "Editor.exe"));
        Assert.Throws<InvalidOperationException>(() => CatalogStore.AddTarget(catalog, editor.Id, "Player.exe"));
        CatalogStore.AddTarget(catalog, editor.Id, "EditorAlt.exe");
        CatalogStore.Edit(catalog, editor.Id, new(DisplayName: "My editor", Category: "Editors",
            Tags: ["writing"], Favorite: true, Executable: "EditorAlt.exe"));
        CatalogStore.Edit(catalog, player.Id, new(Hidden: true));
        CatalogStore.LinkFolder(catalog, editor.Id, data, "Settings");

        CollectionHistory.UpdateRoots(roots, history, catalog);
        var snapshot = CollectionHistory.LatestReviewObservations(history);
        Assert.Equal(2, snapshot.Installations.Count(i => i.CatalogId != null));
        var editorPassport = CollectionHistory.ShowPassport(history, editor.Id);
        var playerPassport = CollectionHistory.ShowPassport(history, player.Id);
        Assert.Equal(Path.Combine(folder, "EditorAlt.exe"), editorPassport.Observations[^1].Executable);
        Assert.Equal(Path.Combine(folder, "Player.exe"), playerPassport.Observations[^1].Executable);
        Assert.Contains(editorPassport.Observations[^1].Folders, f => f.Path == data);
        Assert.Empty(playerPassport.Observations[^1].Folders);
        var repeat = CollectionHistory.UpdateRoots(roots, history, catalog);
        Assert.DoesNotContain(repeat.IdentityChanges, c => c.Kind == "PossibleReplacement");
        Assert.True(CollectionHistory.ShowPassport(history, editor.Id).InLatestSnapshot);
        Assert.True(CollectionHistory.ShowPassport(history, player.Id).InLatestSnapshot);

        var moved = fixture.MoveDirectory("apps/Shared", "holding/Shared");
        fixture.DirectoryAt("apps/Shared");
        fixture.Write("apps/Shared/Editor.exe", Encoding.UTF8.GetBytes("fictional replacement"));
        fixture.Write("apps/Shared/EditorAlt.exe", Encoding.UTF8.GetBytes("fictional replacement alternate"));
        // The independent player remains at the old location with the same bytes.
        fixture.Write("apps/Shared/Player.exe", Encoding.UTF8.GetBytes("fictional Player.exe"));
        Assert.Equal(CatalogStatus.Changed, CatalogStore.Check(CatalogStore.Read(catalog).Single(e => e.Id == editor.Id)));
        Assert.Equal(CatalogStatus.Available, CatalogStore.Check(CatalogStore.Read(catalog).Single(e => e.Id == player.Id)));
        CollectionHistory.UpdateRoots(roots, history, catalog);
        var independent = CollectionHistory.ShowPassport(history, player.Id);
        Assert.True(independent.InLatestSnapshot);
        Assert.Equal(folder, independent.Observations[^1].Path);
        Assert.Empty(independent.Observations[^1].Folders);
        Assert.DoesNotContain(independent.ConfirmedChanges, c => c.Kind == "CatalogPathChanged");
        CatalogStore.Relink(catalog, editor.Id, moved, true);
        var replacement = CatalogStore.Add(catalog, folder, "Editor.exe", "Replacement");
        Assert.NotEqual(editor.Id, replacement.Id);
        Assert.NotEqual(player.Id, replacement.Id);
        CollectionHistory.UpdateRoots(roots, history, catalog);
        var entries = CatalogStore.Read(catalog);
        var restored = entries.Single(e => e.Id == editor.Id);
        var fresh = entries.Single(e => e.Id == replacement.Id);
        Assert.Equal(moved, restored.Path);
        Assert.Equal("EditorAlt.exe", restored.Executable);
        Assert.Contains(restored.Targets, t => t.Executable == "Editor.exe");
        Assert.True(restored.Favorite);
        Assert.Equal("My editor", restored.DisplayName);
        Assert.Contains(restored.Folders, f => f.Path == data);
        Assert.False(fresh.Favorite);
        Assert.Empty(fresh.Folders);
        Assert.Empty(fresh.Targets);
        Assert.Null(fresh.DisplayName);
        var after = CollectionHistory.ShowPassport(history, editor.Id);
        Assert.True(after.InLatestSnapshot);
        Assert.Equal(moved, after.Observations[^1].Path);
        Assert.Contains(after.ConfirmedChanges, c => c.Kind == "CatalogPathChanged");
        Assert.Empty(CollectionHistory.ShowPassport(history, replacement.Id).Observations[^1].Folders);
    }

    [Fact]
    public void TargetCommandsSelectAndRemoveOnlyTheChosenAlternate()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("app");
        foreach (var name in new[] { "One.exe", "Two.exe", "Three.exe" })
            fixture.Write("app/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        var catalog = fixture.FileAt("catalog.json");
        var folder = fixture.PathFor("app");
        Assert.True(CatalogCommands.Run(["catalog", "init", catalog]));
        Assert.True(CatalogCommands.Run(["catalog", "add", catalog, folder, "One.exe"]));
        var id = Assert.Single(CatalogStore.Read(catalog)).Id;
        Assert.True(CatalogCommands.Run(["catalog", "target-add", catalog, id.ToString(), "Two.exe"]));
        Assert.True(CatalogCommands.Run(["catalog", "edit", catalog, id.ToString(), "--exe", "Two.exe"]));
        Assert.True(CatalogCommands.Run(["catalog", "target-add", catalog, id.ToString(), "Three.exe"]));
        Assert.True(CatalogCommands.Run(["catalog", "target-remove", catalog, id.ToString(), "Three.exe"]));
        var entry = Assert.Single(CatalogStore.Read(catalog));
        Assert.Equal("Two.exe", entry.Executable);
        Assert.Equal("One.exe", Assert.Single(entry.Targets).Executable);
        Assert.Throws<ArgumentException>(() => CatalogStore.RemoveTarget(catalog, id, "Two.exe"));
        Assert.True(CatalogCommands.Run(["catalog", "list", catalog]));
        Assert.True(BrowseCommands.Run(["browse", "--catalog", catalog]));
    }
}

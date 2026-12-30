using CORE.History;
using CORE.Library;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IsolatedRecognitionWorkflowTests
{
    [Fact]
    public void CompetingAliasesReachBrowseAndFolderInspectionWithoutCreatingBindings()
    {
        using var fixture = new ConfinedFixture();
        var editor = fixture.DirectoryAt("Editor");
        var player = fixture.DirectoryAt("Player");
        fixture.DirectoryAt("Orbit");
        var saves = fixture.DirectoryAt("Orbit/Saves");
        fixture.Write("Editor/Editor.exe", "fictional editor"u8.ToArray());
        fixture.Write("Player/Player.exe", "fictional player"u8.ToArray());
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, editor, "Editor.exe").Id;
        var second = CatalogStore.Add(catalog, player, "Player.exe").Id;
        Assert.True(CatalogCommands.Run(["catalog", "alias-add", catalog, first.ToString(), "Orbit", "Manual"]));
        Assert.True(CatalogCommands.Run(["catalog", "alias-add", catalog, second.ToString(), "Orbit", "Vendor"]));
        using var output = new StringWriter();
        Assert.True(BrowseCommands.Run(["browse", "--catalog", catalog, "--search", "orb"], output));
        Assert.Contains("Source: Manual | Installation ID: " + first, output.ToString());
        Assert.Contains("Source: Vendor | Installation ID: " + second, output.ToString());
        var report = FolderInspector.Inspect(saves, AppLibrary.FromCatalog(CatalogStore.Read(catalog)));
        Assert.Equal(2, report.AliasHints.Length);
        Assert.Empty(report.Associations);
        Assert.Empty(report.Owners);
        Assert.True(CatalogCommands.Run(["catalog", "alias-remove", catalog, first.ToString(), "Orbit", "Manual"]));
        var remaining = AppLibrary.FromCatalog(CatalogStore.Read(catalog)).SearchAliases("Orbit");
        Assert.Equal(second, Assert.Single(remaining).InstallationId);
        fixture.MoveDirectory("Player", "PreviousPlayer");
        fixture.DirectoryAt("Player");
        fixture.Write("Player/Player.exe", "replacement player"u8.ToArray());
        var replacement = CatalogStore.Add(catalog, player, "Player.exe");
        Assert.Empty(replacement.Aliases);
        var previous = File.ReadAllBytes(catalog);
        Assert.Throws<InvalidOperationException>(() => CatalogStore.AddAlias(catalog, second, "New", "Manual"));
        Assert.Equal(previous, File.ReadAllBytes(catalog));
        Assert.Equal(second, Assert.Single(AppLibrary.FromCatalog(CatalogStore.Read(catalog))
            .SearchAliases("Orbit")).InstallationId);
    }

    [Fact]
    public void BrowsePreservesExplicitSelectionAcrossTieAndStrongerRootEvidence()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var suite = fixture.DirectoryAt("apps/Suite");
        fixture.DirectoryAt("apps/Suite/bin");
        fixture.DirectoryAt("apps/Suite/ui");
        fixture.Write("apps/Suite/bin/Suite.exe", "fictional console"u8.ToArray());
        fixture.Write("apps/Suite/ui/Suite.exe", "fictional interface"u8.ToArray());
        fixture.Write("apps/Suite/SuiteTray.exe", "fictional tray"u8.ToArray());
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        CatalogStore.Add(catalog, suite, Path.Combine("ui", "Suite.exe"));
        var before = File.ReadAllBytes(catalog);

        string Explain()
        {
            using var output = new StringWriter();
            Assert.True(BrowseCommands.Run(["browse", "--root", root, "--catalog", catalog,
                "--explain", "--pe"], output));
            Assert.Equal(before, File.ReadAllBytes(catalog));
            return output.ToString();
        }

        var tied = Explain();
        Assert.Contains("Recommended target: unresolved tie", tied);
        Assert.Contains("No PE version fields observed.", tied);
        Assert.Contains("Selected executable: " + fixture.PathFor("apps/Suite/ui/Suite.exe"), tied);
        fixture.Write("apps/Suite/Suite.exe", "fictional application"u8.ToArray());
        var ranked = Explain();
        Assert.Contains("Recommended target: " + fixture.PathFor("apps/Suite/Suite.exe"), ranked);
        Assert.Contains("Selected executable: " + fixture.PathFor("apps/Suite/ui/Suite.exe"), ranked);
    }

    [Fact]
    public void SnapshotAndCliKeepClaimsOnOriginalServerWhenAnotherCopyAppears()
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("apps");
        var game = fixture.DirectoryAt("apps/Orbit");
        var server = fixture.DirectoryAt("apps/Orbit/Server");
        fixture.DirectoryAt("holding");
        fixture.Write("apps/Orbit/Orbit.exe", "fictional client"u8.ToArray());
        fixture.Write("apps/Orbit/Server/Server.exe", "fictional server"u8.ToArray());
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var parent = CatalogStore.Add(catalog, game, "Orbit.exe").Id;
        var child = CatalogStore.Add(catalog, server, "Server.exe").Id;
        CollectionHistory.Update(root, history, catalog);
        var edge = Assert.Single(CollectionHistory.Relationships(history));
        Assert.Equal((RelationshipKind.Contains, parent, child), (edge.Kind, edge.FromId, edge.ToId));
        Assert.True(PassportCommands.Run(["passport", "relate", history, child.ToString(), parent.ToString(),
            "ChildOf", "Operator", "Dedicated server", "--confirm"]));
        Assert.True(HistoryCommands.Run(["history", "relationships", history]));
        Assert.True(PassportCommands.Run(["passport", "show", history, child.ToString()]));

        fixture.MoveDirectory("apps/Orbit/Server", "holding/Server");
        CollectionHistory.Update(root, history, catalog);
        Assert.False(CollectionHistory.ShowPassport(history, child).InLatestSnapshot);
        fixture.DirectoryAt("apps/Orbit/Server");
        fixture.Write("apps/Orbit/Server/Server.exe", "replacement server"u8.ToArray());
        var replacement = CatalogStore.Add(catalog, server, "Server.exe").Id;
        CollectionHistory.Update(root, history, catalog);
        var edges = CollectionHistory.Relationships(history);
        Assert.Equal(child, Assert.Single(edges, e => e.Kind == RelationshipKind.ChildOf).FromId);
        Assert.Equal(replacement, Assert.Single(edges, e => e.SnapshotNumber == 3).ToId);
        Assert.False(CollectionHistory.ShowPassport(history, child).InLatestSnapshot);
        Assert.True(CollectionHistory.ShowPassport(history, replacement).InLatestSnapshot);
    }
}

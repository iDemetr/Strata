using System.Text;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SharedProductRecognitionTests
{
    [Fact]
    public void InspectionPreservesExplicitSharedLinksAndCopySpecificExclusions()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/app");
        fixture.DirectoryAt("settings");
        fixture.DirectoryAt("settings/private");
        foreach (var name in new[] { "Editor.exe", "Player.exe" })
            fixture.Write("apps/app/" + name, Encoding.UTF8.GetBytes("fictional " + name));
        fixture.Write("settings/settings.json", Encoding.UTF8.GetBytes("{}"));
        fixture.Write("settings/private/private.json", Encoding.UTF8.GetBytes("{}"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var indexPath = fixture.FileAt("index.json");
        var reviewPath = fixture.FileAt("review.json");
        var settings = fixture.PathFor("settings");
        var child = fixture.PathFor("settings/private");
        CatalogStore.Initialize(catalog);
        var editor = CatalogStore.Add(catalog, fixture.PathFor("apps/app"), "Editor.exe");
        var player = CatalogStore.Add(catalog, fixture.PathFor("apps/app"), "Player.exe");
        CatalogStore.LinkFolder(catalog, editor.Id, settings, "Settings");
        CatalogStore.LinkFolder(catalog, player.Id, settings, "Settings");
        var report = FolderInspector.Inspect(settings, AppLibrary.FromCatalog(CatalogStore.Read(catalog)));
        Assert.Equal(2, report.Associations.Length);
        Assert.Contains(report.Associations, b => b.ProductId == editor.Id.ToString("N"));
        Assert.Contains(report.Associations, b => b.ProductId == player.Id.ToString("N"));
        CatalogStore.SetExclusion(catalog, editor.Id, child, true);
        report = FolderInspector.Inspect(child, AppLibrary.FromCatalog(CatalogStore.Read(catalog)));
        Assert.Equal(player.Id.ToString("N"), Assert.Single(report.Associations).ProductId);

        CollectionHistory.UpdateRoots([fixture.PathFor("apps")], history, catalog);
        var snapshot = CollectionHistory.LatestReviewObservations(history);
        var index = PathIndex.Refresh(indexPath, [fixture.PathFor("apps"), settings]);
        var review = DirectoryReview.Build(index, snapshot.Installations, snapshot.CapturedAtUtc);
        DirectoryReview.Save(reviewPath, review);
        var persisted = DirectoryReview.Load(reviewPath);
        var childReview = Assert.Single(persisted.Directories, d => d.Path == child);
        Assert.Contains(childReview.Matches, m => m.InstallationId == player.Id.ToString("N") && m.Kind == "FolderScope");
        Assert.DoesNotContain(childReview.Matches, m => m.InstallationId == editor.Id.ToString("N"));
        var storage = ApplicationStorage.Build(index, snapshot);
        var editorStorage = Assert.Single(storage.Applications, a => a.Id == editor.Id.ToString("N"));
        var playerStorage = Assert.Single(storage.Applications, a => a.Id == player.Id.ToString("N"));
        Assert.False(editorStorage.BindingUncertain);
        Assert.False(playerStorage.BindingUncertain);
        Assert.Equal(3, editorStorage.Total.Files);
        Assert.Equal(4, playerStorage.Total.Files);
        Assert.Equal(3, editorStorage.Shared.Files);
        Assert.Equal(3, playerStorage.Shared.Files);
    }

    [Fact]
    public void NestedProductsNeedIndependentEvidenceAndSupportRemainsSeparate()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/Suite");
        fixture.DirectoryAt("apps/Suite/Editor");
        fixture.DirectoryAt("apps/Suite/Support");
        fixture.DirectoryAt("apps/Suite/Plain");
        void Write(string path) => fixture.Write(path, Encoding.UTF8.GetBytes("fictional " + path));
        Write("apps/Suite/Suite.exe");
        Write("apps/Suite/Editor/Editor.exe");
        Write("apps/Suite/Editor/Editor.dll");
        Write("apps/Suite/Editor/Editor.runtimeconfig.json");
        Write("apps/Suite/Support/Editor.exe");
        Write("apps/Suite/Plain/Plain.exe");
        var result = ApplicationDiscovery.Browse([fixture.PathFor("apps")]);
        var editor = Assert.Single(result.Entries, e => e.Path == fixture.PathFor("apps/Suite/Editor"));
        Assert.NotEqual(DiscoveryStatus.InsufficientEvidence, editor.Status);
        Assert.Equal(fixture.PathFor("apps/Suite/Editor/Editor.exe"), editor.MainExecutable);
        var plain = Assert.Single(result.Entries, e => e.Path == fixture.PathFor("apps/Suite/Plain"));
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, plain.Status);
        Assert.Null(plain.MainExecutable);
        var suite = Assert.Single(result.Entries, e => e.Path == fixture.PathFor("apps/Suite"));
        Assert.Contains(suite.ProductHypotheses, h => h.EntryPoint == fixture.PathFor("apps/Suite/Support/Editor.exe")
            && h.Role == ExecutableRole.PossibleComponent);
        Assert.DoesNotContain(result.Entries, e => e.Path == fixture.PathFor("apps/Suite/Support"));
    }

    [Fact]
    public void LauncherUpdateAndConflictingTargetsRemainDistinct()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        foreach (var folder in new[] { "OrbitLauncher", "Maintenance", "Conflict", "MarkerOnly" })
            fixture.DirectoryAt("apps/" + folder);
        void Write(string path) => fixture.Write(path, Encoding.UTF8.GetBytes("fictional " + path));
        Write("apps/OrbitLauncher/OrbitLauncher.exe");
        Write("apps/Maintenance/Updater.exe");
        Write("apps/Conflict/Conflict.exe");
        Write("apps/Conflict/Other.exe");
        Write("apps/Conflict/setup.exe");
        Write("apps/MarkerOnly/UnityPlayer.dll");
        var entries = ApplicationDiscovery.Browse([fixture.PathFor("apps")]).Entries;
        var launcher = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/OrbitLauncher"));
        Assert.Equal(DiscoveryStatus.FolderRunnable, launcher.Status);
        Assert.Equal(fixture.PathFor("apps/OrbitLauncher/OrbitLauncher.exe"), launcher.MainExecutable);
        var maintenance = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Maintenance"));
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, maintenance.Status);
        Assert.Contains(maintenance.ProductHypotheses, h => h.Role == ExecutableRole.Maintenance);
        var conflict = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Conflict"));
        Assert.True(conflict.Ambiguous);
        Assert.Null(conflict.MainExecutable);
        Assert.Equal(2, conflict.ProductHypotheses.Count(h => h.Role == ExecutableRole.PossibleProduct));
        Assert.Contains(conflict.ProductHypotheses, h => h.Role == ExecutableRole.Maintenance);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence,
            Assert.Single(entries, e => e.Path == fixture.PathFor("apps/MarkerOnly")).Status);
    }

    [Fact]
    public void SameNamesUnderDifferentParentsAndVersionPackagesDoNotMerge()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/VendorA");
        fixture.DirectoryAt("apps/VendorB");
        fixture.DirectoryAt("apps/VendorA/Editor");
        fixture.DirectoryAt("apps/VendorB/Editor");
        fixture.DirectoryAt("apps/Versioned");
        fixture.DirectoryAt("apps/Versioned/v1.2");
        fixture.DirectoryAt("apps/Package");
        void Write(string path) => fixture.Write(path, Encoding.UTF8.GetBytes("fictional " + path));
        foreach (var vendor in new[] { "VendorA", "VendorB" })
        {
            Write($"apps/{vendor}/Editor/Editor.exe");
            Write($"apps/{vendor}/Editor/Editor.dll");
            Write($"apps/{vendor}/Editor/Editor.runtimeconfig.json");
        }
        Write("apps/Versioned/v1.2/Versioned.exe");
        Write("apps/Package/AppxManifest.xml");
        Write("apps/Package/AppxBlockMap.xml");
        Write("apps/Package/Package.exe");
        var entries = ApplicationDiscovery.Browse([fixture.PathFor("apps")]).Entries;
        foreach (var vendor in new[] { "VendorA", "VendorB" })
        {
            var editor = Assert.Single(entries, e => e.Path == fixture.PathFor($"apps/{vendor}/Editor"));
            Assert.NotEqual(DiscoveryStatus.InsufficientEvidence, editor.Status);
            Assert.Equal(fixture.PathFor($"apps/{vendor}/Editor/Editor.exe"), editor.MainExecutable);
        }
        var version = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Versioned"));
        Assert.Contains(fixture.PathFor("apps/Versioned/v1.2"), version.ReleasePaths);
        Assert.DoesNotContain(entries, e => e.Path == fixture.PathFor("apps/Versioned/v1.2"));
        var package = Assert.Single(entries, e => e.Path == fixture.PathFor("apps/Package"));
        Assert.Equal(DiscoveryDisposition.Package, package.Disposition);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, package.Status);
    }
}

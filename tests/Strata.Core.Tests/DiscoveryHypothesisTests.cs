using System;
using System.IO;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DiscoveryHypothesisTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataHypotheses-");

    private string Folder(string relative, params string[] files)
    {
        var path = root.CreateSubdirectory(relative).FullName;
        foreach (var file in files)
        {
            var full = Path.Combine(path, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "");
        }
        return path;
    }

    [Fact]
    public void MatchingStemDoesNotHideOtherApplicationsOrUtilities()
    {
        var bundle = Folder("Bundle", "Bundle.exe", "Editor.exe", "Helper.exe", "Updater.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        var entry = Assert.Single(result.Entries, e => e.Path == bundle);
        Assert.True(entry.Ambiguous);
        Assert.Null(entry.MainExecutable);
        Assert.Equal(2, entry.LaunchCandidates.Length);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Role == ExecutableRole.MainCandidate);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Role == ExecutableRole.PossibleProduct);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Role == ExecutableRole.PossibleComponent);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Role == ExecutableRole.Maintenance);
        Assert.Equal(4, entry.ExecutableHypotheses.Length);
    }

    [Fact]
    public void ExecutableBearingContainerDoesNotHideAChildProduct()
    {
        var suite = Folder("Suite", "Suite.exe");
        var game = Folder(@"Suite\Orbit", "Orbit.exe", "UnityPlayer.dll", "unins000.exe");
        var component = Folder(@"Suite\Renderer", "Renderer.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        Assert.Contains(suite, result.Library.Products.Keys);
        Assert.Contains(game, result.Library.Products.Keys);
        Assert.DoesNotContain(component, result.Library.Products.Keys);
        var hint = Assert.Single(result.Entries, e => e.Path == component);
        Assert.Equal(DiscoveryDisposition.Unknown, hint.Disposition);
        Assert.False(hint.Ambiguous);
        Assert.Equal(DiscoveryUncertainty.CompetingRoles, hint.Uncertainty);
    }

    [Fact]
    public void NestedNameAloneRemainsAnUnresolvedHypothesis()
    {
        Folder("Publisher");
        var nested = Folder(@"Publisher\Editor", "Editor.exe");
        var helper = Folder("RuntimeHelper", "RuntimeHelper.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        Assert.Empty(result.Library.Products);
        var unresolved = Assert.Single(result.Entries, e => e.Path == nested);
        Assert.Equal(DiscoveryDisposition.Unknown, unresolved.Disposition);
        Assert.False(unresolved.Ambiguous);
        Assert.Equal(DiscoveryUncertainty.InsufficientEvidence, unresolved.Uncertainty);
        Assert.Equal(DiscoveryDisposition.Component, Assert.Single(result.Entries, e => e.Path == helper).Disposition);
    }

    [Fact]
    public void VersionsAndArchitecturesRemainOneFolderWithSeparateTargets()
    {
        var editor = Folder("Editor", @"1.0\bin\x64\Editor.exe", @"2.0\bin\x64\Editor.exe",
            @"2.0\bin\x86\Editor.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        var entry = Assert.Single(result.Entries, e => e.Path == editor);
        Assert.Equal(DiscoveryDisposition.Product, entry.Disposition);
        Assert.True(entry.Ambiguous);
        Assert.Null(entry.MainExecutable);
        Assert.Equal(3, entry.LaunchCandidates.Length);
        Assert.Equal(2, entry.ReleasePaths.Length);
        Assert.All(entry.ExecutableHypotheses, h => Assert.Equal(ExecutableRole.ReleaseCandidate, h.Role));
        Assert.Single(result.Library.Products);
        var history = Path.Combine(root.FullName, "history.json");
        var first = CollectionHistory.Update(root.FullName, history);
        var second = CollectionHistory.Update(root.FullName, history);
        Assert.Empty(Assert.Single(first.Installations).Executables);
        Assert.Contains(second.IdentityChanges, c => c.Kind == "AmbiguousIdentity");
    }

    [Fact]
    public void NestedCollectionKeepsDistinctTargetsWithoutSelectingOne()
    {
        Folder("Collection");
        var folder = Folder(@"Collection\Bundle", "Bundle.exe", "Editor.exe", "Viewer.exe", "unins000.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        var entry = Assert.Single(result.Entries, e => e.Path == folder);
        Assert.Equal(DiscoveryDisposition.PossibleCollection, entry.Disposition);
        Assert.Equal(DiscoveryUncertainty.MultipleLaunchTargets, entry.Uncertainty);
        Assert.Null(entry.MainExecutable);
        Assert.Equal(3, entry.LaunchCandidates.Length);
        Assert.Empty(result.Library.Products);
    }

    [Fact]
    public void PackageAndMaintenanceAreNotApplications()
    {
        var package = Folder("Package", "AppxManifest.xml", "AppxBlockMap.xml", "Package.exe");
        var utility = Folder("Install", "setup.exe", "Updater.exe");
        var result = ApplicationDiscovery.Browse(new[] { root.FullName });
        Assert.Empty(result.Library.Products);
        Assert.Equal(DiscoveryDisposition.Package, Assert.Single(result.Entries, e => e.Path == package).Disposition);
        Assert.Contains(result.Artifacts, a => a.Path == package && a.Kind == DiscoveredArtifactKind.WindowsPackage);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, Assert.Single(result.Entries, e => e.Path == utility).Status);
    }

    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void DirectStandaloneLauncherIsWeakProductButServicesAndSupportAreNot()
    {
        var launcher = Folder("Toolset", "StartLauncher.exe");
        var service = Folder("Service", "Service.exe");
        var support = Folder("SupportOnly", @"Support\StartLauncher.exe");
        var other = Folder("Editor", "Editor.exe", "EditorLauncher.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        var entry = Assert.Single(result.Entries, e => e.Path == launcher);
        Assert.Equal(DiscoveryStatus.FolderRunnable, entry.Status);
        Assert.Contains(entry.Evidence, e => e.Contains("weak hypothesis"));
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, Assert.Single(result.Entries, e => e.Path == service).Status);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, Assert.Single(result.Entries, e => e.Path == support).Status);
        Assert.Equal(Path.Combine(other, "Editor.exe"), Assert.Single(result.Entries, e => e.Path == other).MainExecutable);
    }

    [Fact]
    public void ParentExecutableAloneCannotEstablishChildOwnership()
    {
        Folder("Suite", "Suite.exe");
        var child = Folder(@"Suite\Editor", "Editor.exe");
        var support = Folder(@"Suite\Worker", "WorkerService.exe");
        var result = ApplicationDiscovery.Discover(new[] { root.FullName });
        var entry = Assert.Single(result.Entries, e => e.Path == child);
        Assert.Equal(DiscoveryDisposition.Unknown, entry.Disposition);
        Assert.Equal(DiscoveryUncertainty.CompetingRoles, entry.Uncertainty);
        Assert.Null(entry.MainExecutable);
        Assert.Contains(entry.ExecutableHypotheses, h => h.Role == ExecutableRole.MainCandidate);
        Assert.Equal(DiscoveryStatus.InsufficientEvidence, Assert.Single(result.Entries, e => e.Path == support).Status);
    }}
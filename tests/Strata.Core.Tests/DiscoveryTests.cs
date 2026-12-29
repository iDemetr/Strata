using System;
using System.IO;
using CORE.Library;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DiscoveryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataDiscovery-");

    private DirectoryInfo Folder(string relativePath, params string[] files)
    {
        var folder = root.CreateSubdirectory(relativePath);
        foreach (var file in files)
            File.WriteAllText(Path.Combine(folder.FullName, file), "");
        return folder;
    }

    [Fact]
    public void RepeatedDiscoveryKeepsOneProductPerApplicationFolder()
    {
        var apps = Folder("Apps");
        var game = Folder(@"Apps\Star Voyage", "StarVoyage.exe", "UnityPlayer.dll", "GameAssembly.dll", "Updater.exe");
        var editor = Folder(@"Apps\InkPad", "InkPad.EXE", "settings.json");
        Folder(@"Apps\Empty");

        foreach (var path in new[] { apps.FullName, apps.FullName + Path.DirectorySeparatorChar })
        {
            var library = ApplicationDiscovery.Discover(path);
            Assert.Equal(2, library.Products.Count);
            Assert.Equal(TypeEntity.Game, library.Products[game.FullName].Type);
            Assert.Equal(TypeEntity.Application, library.Products[editor.FullName].Type);
            foreach (var expected in new[] { game, editor })
            {
                var product = library.Products[expected.FullName];
                Assert.Equal(expected.Name, product.Name);
                Assert.Equal(expected.FullName, product.Key);
            }
        }
    }

    [Theory]
    [InlineData("Updater.exe")]
    [InlineData("SETUP.EXE")]
    [InlineData("uninstall.exe")]
    [InlineData("unins000.exe")]
    public void MaintenanceToolAloneIsNotAProduct(string executable)
    {
        Folder("Example", executable);
        Assert.Empty(ApplicationDiscovery.Discover(root.FullName).Products);
    }

    [Fact]
    public void IgnoresUnrelatedFilesAndApplicationsOutsideImmediateChildren()
    {
        File.WriteAllText(Path.Combine(root.FullName, "Root.exe"), "");
        Folder("Documents", "manual.exe.txt", "notes.log", "settings.json");
        Folder(@"Archives\NestedApp", "NestedApp.exe", "config.ini");
        Folder(@"Projects\Folder.exe");
        Assert.Empty(ApplicationDiscovery.Discover(root.FullName).Products);
    }

    [Fact]
    public void InspectorLinksSavesToTheDiscoveredGame()
    {
        var apps = Folder("Apps");
        var game = Folder(@"Apps\Star Voyage", "StarVoyage.exe", "UnityPlayer.dll", "GameAssembly.dll", "Updater.exe");
        Folder(@"Apps\InkPad", "InkPad.exe", "settings.json");
        var saves = Folder(@"UserData\Star Voyage\Saves", "slot1.sav");

        var library = ApplicationDiscovery.Discover(apps.FullName);
        var report = FolderInspector.Inspect(saves.FullName, library);
        Assert.Equal("Saves", Assert.Single(report.Candidates).Detector);
        Assert.Equal(game.FullName, Assert.Single(report.Owners).Key);
    }

    [Fact]
    public void MissingRootIsNotAnEmptyCollection()
    {
        Assert.Throws<DirectoryNotFoundException>(() =>
            ApplicationDiscovery.Discover(Path.Combine(root.FullName, "Missing")));
    }

    public void Dispose() => root.Delete(recursive: true);
}

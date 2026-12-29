using System;
using System.IO;
using System.Linq;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DiscoveryArtifactTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataArtifacts-");

    private string Folder(string relative, params string[] files)
    {
        var folder = root.CreateSubdirectory(relative).FullName;
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), "");
        return folder;
    }

    [Fact]
    public void ExtensionDirectoriesRecognizeOneLevelOfAddons()
    {
        var collection = Folder("Collection");
        var extension = Folder(@"Collection\Host\Extensions\Addon", "extension.vsixmanifest", "addon.dll");
        Folder(@"Collection\Host\Extensions\Unrelated", "other.dll");
        Folder(@"Collection\Host\Extensions\Addon\Nested", "extension.vsixmanifest", "nested.dll");
        var result = ApplicationDiscovery.Browse(new[] { collection });
        Assert.Equal(extension, Assert.Single(result.Artifacts).Path);
        Assert.Equal(DiscoveredArtifactKind.Extension, result.Artifacts[0].Kind);
    }

    [Fact]
    public void ArtifactsRemainSeparateFromApplicationsAndModules()
    {
        var collection = Folder("Collection", "one.msix", "two.appx", "library.nupkg", "loose.vst3");
        var app = Folder(@"Collection\Host", "Host.exe");
        var plugins = Folder(@"Collection\Host\Plugins", "Synth.vst3", "Legacy.vst", "random.dll");
        var vstFolder = Folder(@"Collection\Host\Plugins\Instrument.vst3");
        var package = Folder(@"Collection\WindowsPackage", "AppxManifest.xml", "AppxBlockMap.xml", "package.json");
        var extension = Folder(@"Collection\EditorExtension", "extension.vsixmanifest", "[Content_Types].xml");
        var result = ApplicationDiscovery.Browse(new[] { collection });
        Assert.Equal(8, result.Artifacts.Count);
        Assert.Contains(result.Artifacts, a => a.Path == package && a.Kind == DiscoveredArtifactKind.WindowsPackage);
        Assert.Contains(result.Artifacts, a => a.Path == extension && a.Kind == DiscoveredArtifactKind.Extension);
        Assert.Contains(result.Artifacts, a => a.Path == vstFolder && a.Kind == DiscoveredArtifactKind.Plugin);
        Assert.Contains(result.Artifacts, a => a.Path == Path.Combine(plugins, "Synth.vst3"));
        Assert.Contains(result.Artifacts, a => a.Path == Path.Combine(plugins, "Legacy.vst"));
        Assert.Contains(result.Artifacts, a => a.Kind == DiscoveredArtifactKind.NuGetPackage);
        Assert.Equal(2, result.Artifacts.Count(a => a.Kind == DiscoveredArtifactKind.PackageArchive));
        Assert.DoesNotContain(result.Artifacts, a => a.Path.EndsWith("loose.vst3", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(app, Assert.Single(result.Library.Products).Key);
    }

    [Fact]
    public void LoneManifestsAndUnrelatedFilesAreNotArtifacts()
    {
        var collection = Folder("Collection");
        Folder(@"Collection\Incomplete", "AppxManifest.xml", "package.json", "library.dll");
        Folder(@"Collection\Other", "extension.vsixmanifest", "notes.txt");
        Folder(@"Collection\Random", "sound.vst3", "random.dll");
        Folder(@"Collection\Documents\Nested", "hidden.msix");
        var result = ApplicationDiscovery.Browse(new[] { collection });
        Assert.Empty(result.Artifacts);
        Assert.Empty(result.Library.Products);
    }

    [Fact]
    public void ExplicitlySelectedArchiveRootIsStillScanned()
    {
        var archive = Folder("Archive");
        var tool = Folder(@"Archive\Tool", "Tool.exe");
        var result = ApplicationDiscovery.Discover(new[] { archive });
        Assert.Equal(tool, Assert.Single(result.Library.Products).Key);
    }

    public void Dispose() => root.Delete(recursive: true);
}
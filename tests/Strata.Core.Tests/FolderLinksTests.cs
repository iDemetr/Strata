using System;
using System.IO;
using System.Linq;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class FolderLinksTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory("StrataLinks-");
    private readonly string apps;
    private readonly string data;

    public FolderLinksTests()
    {
        apps = sandbox.CreateSubdirectory("Apps").FullName;
        data = sandbox.CreateSubdirectory("UserData").FullName;
    }

    private static string Folder(string root, string path, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, path)).FullName;
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), "");
        return folder;
    }

    [Fact]
    public void FindsSavesAndSettingsWithoutProvidingTheirPaths()
    {
        var game = Folder(apps, "Star Voyage", "StarVoyage.exe", "UnityPlayer.dll", "Updater.exe");
        var saves = Folder(data, @"Studio\Star Voyage\Saves", "slot.sav");
        var settings = Folder(data, @"Studio\Star Voyage\Settings", "settings.json");
        var local = Folder(game, "Config", "settings.ini");
        var discovery = ApplicationDiscovery.Discover(new[] { apps });

        var result = FolderLinks.FindData(game, discovery, [data]);
        Assert.Contains(result.Folders, f => f.Path == saves && f.Role == "Saves");
        Assert.Contains(result.Folders, f => f.Path == settings && f.Role == "Config");
        Assert.Contains(result.Folders, f => f.Path == local && f.Role == "Config");
        Assert.Single(result.Components);
        var reverse = FolderLinks.Inspect(saves, discovery, [data]);
        Assert.Equal("Saves", reverse.Role);
        Assert.Equal(game, Assert.Single(reverse.Owners).ProductPath);
        Assert.Single(reverse.Components);
        var unknown = Folder(data, "Unrelated", "notes.txt");
        var report = FolderLinks.Inspect(unknown, discovery, [data]);
        Assert.Equal("Unknown", report.Role);
        Assert.Equal("Unknown", report.Ownership);
    }

    [Fact]
    public void SharedPublisherAndNameCollisionRemainDistinct()
    {
        var first = Folder(apps, "InkPad", "InkPad.exe");
        var second = Folder(apps, "Viewer", "Viewer.exe");
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;
        var copy = Folder(other, "InkPad", "InkPad.exe");
        var shared = Folder(data, "Studio", "settings.json");
        var collision = Folder(data, @"InkPad\Settings", "settings.json");
        var discovery = ApplicationDiscovery.Discover(new[] { apps, other });
        var publishers = new[] { new PublisherAssociation(first, "Studio"), new PublisherAssociation(second, "Studio") };
        var report = FolderLinks.Inspect(shared, discovery, [data], publishers: publishers);
        Assert.Equal("Shared", report.Ownership);
        Assert.Equal(2, report.Owners.Length);
        Assert.Equal("Unknown", FolderLinks.Inspect(shared, discovery, [data],
            publishers: [new(first, "Studio")]).Ownership);
        var ambiguous = FolderLinks.Inspect(collision, discovery, [data]);
        Assert.Equal("Ambiguous", ambiguous.Ownership);
        Assert.Contains(ambiguous.Owners, o => o.ProductPath == copy);
    }

    [Fact]
    public void CorrectionPersistsAcrossRescanButDoesNotFollowReplacement()
    {
        var product = Folder(apps, "InkPad", "InkPad.exe");
        var folder = Folder(data, @"Unrelated\Saves", "slot.sav");
        var corrections = Path.Combine(sandbox.FullName, "corrections.json");
        var discovery = ApplicationDiscovery.Discover(new[] { apps });
        FolderLinks.SetCorrection(folder, product, corrections, discovery);
        var rescanned = ApplicationDiscovery.Discover(new[] { apps });
        Assert.Equal("Manual", FolderLinks.Inspect(folder, rescanned, [data], corrections).Ownership);
        File.WriteAllText(Path.Combine(product, "InkPad.exe"), "replacement executable");
        var replaced = ApplicationDiscovery.Discover(new[] { apps });
        var report = FolderLinks.Inspect(folder, replaced, [data], corrections);
        Assert.Equal("UnresolvedCorrection", report.Ownership);
        Assert.Empty(report.Owners);
    }

    [Fact]
    public void InvalidCorrectionFileIsNeverOverwritten()
    {
        var product = Folder(apps, "InkPad", "InkPad.exe");
        var folder = Folder(data, "Unknown");
        var corrections = Path.Combine(sandbox.FullName, "foreign.json");
        File.WriteAllText(corrections, "{\"unrelated\":true}");
        var original = File.ReadAllBytes(corrections);
        Assert.Throws<InvalidDataException>(() => FolderLinks.SetCorrection(folder, product, corrections,
            ApplicationDiscovery.Discover(new[] { apps })));
        Assert.Equal(original, File.ReadAllBytes(corrections));
    }

    [Fact]
    public void DoesNotFollowDirectoryRedirects()
    {
        var product = Folder(apps, "Star Voyage", "StarVoyage.exe");
        var outside = sandbox.CreateSubdirectory("Outside").FullName;
        Folder(outside, @"Star Voyage\Saves", "slot.sav");
        var alias = Path.Combine(data, "Redirect");
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var arg in new[] { "/c", "mklink", "/J", alias, outside }) start.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(start)!;
        var message = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, message);
        try
        {
            var discovery = ApplicationDiscovery.Discover(new[] { apps });
            Assert.Empty(FolderLinks.FindData(product, discovery, [data]).Folders);
            Assert.Throws<IOException>(() => FolderLinks.Inspect(alias, discovery, [data]));
        }
        finally { Directory.Delete(alias); }
    }

    public void Dispose() => sandbox.Delete(recursive: true);
}

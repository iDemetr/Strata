using System;
using System.IO;
using CORE.History;
using Xunit;

namespace Strata.Core.Tests;

public sealed class HistoryTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory("StrataHistory-");
    private readonly string apps;
    private readonly string history;

    public HistoryTests()
    {
        apps = sandbox.CreateSubdirectory("Apps").FullName;
        history = Path.Combine(sandbox.FullName, "history.json");
    }

    private string Install(string name, params string[] files)
    {
        var path = Directory.CreateDirectory(Path.Combine(apps, name)).FullName;
        foreach (var file in files)
            File.WriteAllText(Path.Combine(path, file), "");
        return path;
    }

    [Fact]
    public void ComparesOnlyWithLastSuccessfulSnapshotAndLeavesUserDataAlone()
    {
        var game = Install("Star Voyage", "StarVoyage.exe", "UnityPlayer.dll", "Updater.exe");
        var editor = Install("InkPad", "InkPad.exe");
        var shared = sandbox.CreateSubdirectory(@"Data\Studio");
        var save = Path.Combine(shared.CreateSubdirectory(@"Star Voyage\Saves").FullName, "slot.sav");
        var sharedConfig = Path.Combine(shared.FullName, "settings.json");
        File.WriteAllText(save, "progress");
        File.WriteAllText(sharedConfig, "{}");

        var first = CollectionHistory.Update(apps, history);
        Assert.True(first.IsBaseline);
        Assert.Equal(1, first.SnapshotCount);
        Assert.Empty(first.Missing);
        Assert.True(File.Exists(history));

        Directory.Move(game, Path.Combine(sandbox.FullName, "OutsideCollection"));
        var viewer = Install("Viewer", "Viewer.exe");
        var second = CollectionHistory.Update(apps + Path.DirectorySeparatorChar, history);
        Assert.False(second.IsBaseline);
        Assert.Equal(2, second.SnapshotCount);
        Assert.Equal(viewer, Assert.Single(second.Added));
        Assert.Equal(game, Assert.Single(second.Missing));
        Assert.Equal(editor, Assert.Single(second.Unchanged));

        var third = CollectionHistory.Update(apps, history);
        Assert.Equal(3, third.SnapshotCount);
        Assert.Empty(third.Missing);
        Assert.Empty(third.Added);
        Assert.Equal(2, third.Unchanged.Count);
        Assert.Equal("progress", File.ReadAllText(save));
        Assert.Equal("{}", File.ReadAllText(sharedConfig));
    }

    [Fact]
    public void UnavailableCollectionPreservesTheLastSuccessfulSnapshot()
    {
        var editor = Install("InkPad", "InkPad.exe");
        CollectionHistory.Update(apps, history);
        var original = File.ReadAllBytes(history);
        var offline = Path.Combine(sandbox.FullName, "Offline");
        Directory.Move(apps, offline);

        Assert.ThrowsAny<IOException>(() => CollectionHistory.Update(apps, history));
        Assert.Equal(original, File.ReadAllBytes(history));

        Directory.Move(offline, apps);
        var resumed = CollectionHistory.Update(apps, history);
        Assert.Equal(2, resumed.SnapshotCount);
        Assert.Equal(editor, Assert.Single(resumed.Unchanged));
        Assert.Empty(resumed.Missing);
        Assert.Empty(resumed.Added);
    }

    [Fact]
    public void HistoryCannotBeReusedForAnotherCollection()
    {
        Install("InkPad", "InkPad.exe");
        CollectionHistory.Update(apps, history);
        var original = File.ReadAllBytes(history);
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;

        var error = Record.Exception(() => { CollectionHistory.Update(other, history); });

        Assert.NotNull(error);
        Assert.Equal(original, File.ReadAllBytes(history));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("null")]
    public void InvalidHistoryIsNotSilentlyReplaced(string content)
    {
        File.WriteAllText(history, content);
        var original = File.ReadAllBytes(history);

        var error = Record.Exception(() => { CollectionHistory.Update(apps, history); });

        Assert.NotNull(error);
        Assert.Equal(original, File.ReadAllBytes(history));
    }

    [Fact]
    public void TraceKeepsFormerOwnerWithoutTouchingOrRescanningCollection()
    {
        var game = Install("Star Voyage", "StarVoyage.exe");
        var saves = sandbox.CreateSubdirectory(@"Data\Star Voyage\Saves").FullName;
        CollectionHistory.Update(apps, history);
        var moved = Path.Combine(sandbox.FullName, "Moved");
        Directory.Move(game, moved);
        CollectionHistory.Update(apps, history);
        CollectionHistory.Update(apps, history);
        var bytes = File.ReadAllBytes(history);
        Directory.Move(moved, game);
        var trace = CollectionHistory.Trace(saves, history);
        var previous = Assert.Single(trace.Observations);
        Assert.False(previous.InLatestSnapshot);
        Assert.Equal(game, previous.Owner.Key);
        Assert.Equal(bytes, File.ReadAllBytes(history));
        CollectionHistory.Update(apps, history);
        Assert.True(Assert.Single(CollectionHistory.Trace(saves, history).Observations).InLatestSnapshot);
    }

    [Fact]
    public void TraceDistinguishesActiveAndFormerAliases()
    {
        var old = Install("Photo Editor", "Photo.exe");
        CollectionHistory.Update(apps, history);
        Directory.Move(old, Path.Combine(apps, "PhotoEditor"));
        CollectionHistory.Update(apps, history);
        var data = sandbox.CreateSubdirectory(@"PhotoEditor\Settings").FullName;
        var owners = CollectionHistory.Trace(data, history).Observations;
        Assert.Equal(2, owners.Length);
        Assert.True(owners[0].InLatestSnapshot);
        Assert.False(owners[1].InLatestSnapshot);
        Assert.Equal(old, owners[1].Owner.Key);
    }

    [Fact]
    public void TraceDoesNotCreateMissingHistory()
    {
        Assert.Throws<FileNotFoundException>(() => CollectionHistory.Trace(apps, history));
        Assert.False(File.Exists(history));
    }

    public void Dispose() => sandbox.Delete(recursive: true);
}

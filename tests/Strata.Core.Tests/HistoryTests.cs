using System;
using System.IO;
using System.Linq;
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

    [Fact]
    public void MoveAcrossRootsAndReplacementKeepSeparateEvidence()
    {
        var old = Install("InkPad", "InkPad.exe");
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;
        var first = CollectionHistory.UpdateRoots([apps, other], history);
        var originalId = Assert.Single(first.Installations).Id;
        var moved = Path.Combine(other, "InkStudio");
        Directory.Move(old, moved);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "Replacement.exe"), "different product");

        var delta = CollectionHistory.UpdateRoots([other, apps], history);
        Assert.Contains(moved, delta.Added);
        Assert.Contains(old, delta.Unchanged);
        Assert.Equal(originalId, Assert.Single(delta.Installations, i => i.Paths.Contains(moved)).Id);
        Assert.NotEqual(originalId, Assert.Single(delta.Installations, i => i.Paths.Contains(old)).Id);
        Assert.Contains(delta.IdentityChanges, c => c.Kind == "PossibleMoveOrRename");
        Assert.Contains(delta.IdentityChanges, c => c.Kind == "PossibleReplacement");
    }

    [Fact]
    public void DisconnectedRootPreservesAllPreviousObservations()
    {
        Install("InkPad", "InkPad.exe");
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;
        Directory.CreateDirectory(Path.Combine(other, "Viewer"));
        File.WriteAllText(Path.Combine(other, "Viewer", "Viewer.exe"), "");
        var first = CollectionHistory.UpdateRoots([apps, other], history);
        var bytes = File.ReadAllBytes(history);
        var offline = Path.Combine(sandbox.FullName, "Offline");
        Directory.Move(other, offline);
        Assert.ThrowsAny<IOException>(() => CollectionHistory.UpdateRoots([apps, other], history));
        Assert.Equal(bytes, File.ReadAllBytes(history));
        Directory.Move(offline, other);
        var resumed = CollectionHistory.UpdateRoots([apps, other], history);
        Assert.Equal(2, resumed.SnapshotCount);
        Assert.Equal(first.Installations.Select(i => i.Id).OrderBy(i => i),
            resumed.Installations.Select(i => i.Id).OrderBy(i => i));
        Assert.Empty(resumed.Missing);
    }

    [Fact]
    public void JunctionIsAnAliasForOneObservedInstallation()
    {
        var product = Install("InkPad", "InkPad.exe");
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;
        var alias = Path.Combine(other, "InkAlias");
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add("mklink");
        start.ArgumentList.Add("/J");
        start.ArgumentList.Add(alias);
        start.ArgumentList.Add(product);
        using var process = System.Diagnostics.Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stdout + stderr);
        try
        {
            var first = CollectionHistory.UpdateRoots([apps, other], history);
            var installation = Assert.Single(first.Installations);
            Assert.Contains(product, installation.Paths);
            Assert.Contains(alias, installation.Paths);
            var disconnected = Path.Combine(sandbox.FullName, "Offline");
            Directory.Move(other, disconnected);
            var bytes = File.ReadAllBytes(history);
            Assert.ThrowsAny<IOException>(() => CollectionHistory.UpdateRoots([apps, other], history));
            Assert.Equal(bytes, File.ReadAllBytes(history));
            Directory.Move(disconnected, other);
            var resumed = CollectionHistory.UpdateRoots([apps, other], history);
            Assert.Equal(installation.Id, Assert.Single(resumed.Installations).Id);
            Assert.Empty(resumed.IdentityChanges);
            Directory.Delete(alias);
            var withoutAlias = CollectionHistory.UpdateRoots([apps, other], history);
            Assert.Equal(installation.Id, Assert.Single(withoutAlias.Installations).Id);
            Assert.Empty(withoutAlias.IdentityChanges);
            start.ArgumentList.Clear();
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add("mklink");
            start.ArgumentList.Add("/J");
            start.ArgumentList.Add(alias);
            start.ArgumentList.Add(product);
            using var recreated = System.Diagnostics.Process.Start(start)!;
            recreated.WaitForExit();
            Assert.Equal(0, recreated.ExitCode);
            var withAlias = CollectionHistory.UpdateRoots([apps, other], history);
            Assert.Equal(installation.Id, Assert.Single(withAlias.Installations).Id);
            Assert.Empty(withAlias.IdentityChanges);
        }
        finally
        {
            if (Directory.Exists(alias))
                Directory.Delete(alias);
        }
    }

    [Fact]
    public void IdenticalEvidenceAtTwoLocationsRemainsAmbiguous()
    {
        var first = Install("InkPad", "InkPad.exe");
        var second = Install("InkCopy", "InkPad.exe");
        var timestamp = File.GetLastWriteTimeUtc(Path.Combine(first, "InkPad.exe"));
        File.SetLastWriteTimeUtc(Path.Combine(second, "InkPad.exe"), timestamp);
        CollectionHistory.Update(apps, history);
        var delta = CollectionHistory.Update(apps, history);
        Assert.Equal(2, delta.Installations.Count);
        Assert.NotEqual(delta.Installations[0].Id, delta.Installations[1].Id);
        Assert.Contains(delta.IdentityChanges, c => c.Kind == "AmbiguousIdentity");
    }

    [Fact]
    public void MultiRootOptInDoesNotAllowChangingAnExistingRootSet()
    {
        Install("InkPad", "InkPad.exe");
        var other = sandbox.CreateSubdirectory("OtherApps").FullName;
        CollectionHistory.Update(apps, history);
        var bytes = File.ReadAllBytes(history);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.UpdateRoots([apps, other], history));
        Assert.Equal(bytes, File.ReadAllBytes(history));
        var multiHistory = Path.Combine(sandbox.FullName, "multi.json");
        CollectionHistory.UpdateRoots([apps, other], multiHistory);
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.Update(apps, multiHistory));
        Assert.Throws<InvalidOperationException>(() => CollectionHistory.UpdateRoots([other], multiHistory));
    }
    [Theory]
    [InlineData("duplicate-id")]
    [InlineData("invalid-physical-path")]
    [InlineData("wrong-root")]
    public void CorruptInstallationMetadataIsRejectedWithoutWriting(string corruption)
    {
        Install("InkPad", "InkPad.exe");
        Install("Viewer", "Viewer.exe");
        CollectionHistory.UpdateRoots([apps], history);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(history))!;
        var installations = json["Snapshots"]![0]!["Installations"]!.AsArray();
        switch (corruption)
        {
            case "duplicate-id":
                installations[1]!["Id"] = installations[0]!["Id"]!.GetValue<string>();
                break;
            case "invalid-physical-path":
                installations[0]!["PhysicalPath"] = Path.Combine(apps, "Unknown");
                break;
            case "wrong-root":
                json["Root"] = Path.Combine(sandbox.FullName, "Unknown");
                break;
        }
        File.WriteAllText(history, json.ToJsonString());
        var bytes = File.ReadAllBytes(history);
        Assert.Throws<InvalidDataException>(() => CollectionHistory.UpdateRoots([apps], history));
        Assert.Equal(bytes, File.ReadAllBytes(history));
    }

    [Fact]
    public void LegacyVersionOneHistoryIsReadAndExtended()
    {
        var product = Install("InkPad", "InkPad.exe");
        var legacy = new
        {
            Version = 1,
            Root = apps,
            Snapshots = new[] { new { CapturedAtUtc = DateTimeOffset.UtcNow, Products = new[] { product } } }
        };
        File.WriteAllText(history, System.Text.Json.JsonSerializer.Serialize(legacy));
        var delta = CollectionHistory.Update(apps, history);
        Assert.Equal(2, delta.SnapshotCount);
        Assert.Equal(product, Assert.Single(delta.Unchanged));
        Assert.Empty(delta.Added);
        Assert.Empty(delta.Missing);
        Assert.Single(delta.Installations);
        Assert.Equal(3, CollectionHistory.Update(apps, history).SnapshotCount);
    }
    public void Dispose() => sandbox.Delete(recursive: true);

    [Fact]
    public void PresentButUnresolvedPathIsNotMissingOrAssignedToReplacement()
    {
        var publisher = Directory.CreateDirectory(Path.Combine(apps, "Publisher")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(publisher, "Orbit")).FullName;
        var exe = Path.Combine(game, "Orbit.exe");
        var marker = Path.Combine(game, "UnityPlayer.dll");
        File.WriteAllText(exe, "original");
        File.WriteAllText(marker, "");
        var original = Assert.Single(CollectionHistory.Update(apps, history).Installations);

        File.Delete(marker);
        var uncertain = CollectionHistory.Update(apps, history);
        Assert.Equal(game, Assert.Single(uncertain.UnresolvedPaths));
        Assert.Empty(uncertain.Missing);
        Assert.Empty(uncertain.Installations);
        Assert.Equal(game, Assert.Single(CollectionHistory.Update(apps, history).UnresolvedPaths));

        File.WriteAllText(exe, "different replacement executable");
        File.WriteAllText(marker, "");
        var replacement = CollectionHistory.Update(apps, history);
        Assert.NotEqual(original.Id, Assert.Single(replacement.Installations).Id);
        Assert.Contains(replacement.IdentityChanges, c => c.Kind == "PossibleReplacement");
        Assert.Empty(replacement.UnresolvedPaths);
        Assert.Empty(replacement.Missing);
    }

    [Fact]
    public void UnresolvedThenAbsentIsReportedMissing()
    {
        var publisher = Directory.CreateDirectory(Path.Combine(apps, "Publisher")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(publisher, "Orbit")).FullName;
        File.WriteAllText(Path.Combine(game, "Orbit.exe"), "");
        var marker = Path.Combine(game, "UnityPlayer.dll");
        File.WriteAllText(marker, "");
        CollectionHistory.Update(apps, history);
        File.Delete(marker);
        Assert.Equal(game, Assert.Single(CollectionHistory.Update(apps, history).UnresolvedPaths));
        Directory.Delete(game, recursive: true);
        var missing = CollectionHistory.Update(apps, history);
        Assert.Equal(game, Assert.Single(missing.Missing));
        Assert.Empty(missing.UnresolvedPaths);
    }

    [Fact]
    public void ResolvedAgainWithSameEvidenceKeepsIdentity()
    {
        var publisher = Directory.CreateDirectory(Path.Combine(apps, "Publisher")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(publisher, "Orbit")).FullName;
        File.WriteAllText(Path.Combine(game, "Orbit.exe"), "original");
        var marker = Path.Combine(game, "UnityPlayer.dll");
        File.WriteAllText(marker, "");
        var original = Assert.Single(CollectionHistory.Update(apps, history).Installations);
        File.Delete(marker);
        CollectionHistory.Update(apps, history);
        File.WriteAllText(marker, "");
        var restored = CollectionHistory.Update(apps, history);
        Assert.Equal(original.Id, Assert.Single(restored.Installations).Id);
        Assert.Empty(restored.IdentityChanges);
    }
    [Fact]
    public void EqualCopyDoesNotInheritIdentityFromPresentUnresolvedPath()
    {
        var publisher = Directory.CreateDirectory(Path.Combine(apps, "Publisher")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(publisher, "Orbit")).FullName;
        var exe = Path.Combine(game, "Orbit.exe");
        var marker = Path.Combine(game, "UnityPlayer.dll");
        File.WriteAllText(exe, "original");
        File.WriteAllText(marker, "");
        var original = Assert.Single(CollectionHistory.Update(apps, history).Installations);
        File.Delete(marker);
        var other = Directory.CreateDirectory(Path.Combine(publisher, "OtherOrbit")).FullName;
        var copy = Path.Combine(other, "Orbit.exe");
        File.Copy(exe, copy);
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(exe));
        File.WriteAllText(Path.Combine(other, "UnityPlayer.dll"), "");
        var scan = CollectionHistory.Update(apps, history);
        Assert.Equal(game, Assert.Single(scan.UnresolvedPaths));
        Assert.NotEqual(original.Id, Assert.Single(scan.Installations).Id);
        Assert.Empty(scan.Missing);
    }}

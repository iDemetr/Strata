using System.IO.Compression;
using System.Text;
using CORE.Backup;
using Xunit;

namespace Strata.Core.Tests;

public sealed class BackupArchiveTests
{

    [Fact]
    public void ChangedSourceBytesAbortZipWrite()
    {
        byte[] original = [1, 2, 3];
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original));
        var entry = new BackupEntry("r0001", "save.sav", false, original.Length, hash);
        var manifest = new BackupManifest(1, Guid.NewGuid(), DateTimeOffset.UtcNow,
            [new BackupRoot("r0001", "absolute", "fictional", false)], [entry]);
        using var output = new MemoryStream();
        var format = new CORE.Modules.ZipBackupModule();
        Assert.Throws<InvalidDataException>(() => format.Write(output, manifest,
            _ => new MemoryStream([1, 2, 4]), CancellationToken.None));
    }

    [Fact]
    public void CaseOnlySelectionsAreRejectedBeforePublication()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1]);
        var archive = fixture.FileAt("snapshot.zip");
        Assert.Throws<IOException>(() => BackupArchive.Create(archive,
            [fixture.PathFor("save.sav"), fixture.PathFor("SAVE.SAV")]));
        Assert.False(File.Exists(fixture.PathFor("snapshot.zip")));
    }

    [Fact]
    public void IncorrectManifestCrcFailsBeforeRestore()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1, 2, 3]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("save.sav")]);
        var destination = fixture.DirectoryAt("restore");
        var bytes = File.ReadAllBytes(fixture.PathFor("snapshot.zip"));
        var changed = false;
        // Locate the central-directory record by its signature and exact entry name.
        for (var i = 0; i <= bytes.Length - 46; i++)
        {
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i, 4)) != 0x02014b50)
                continue;
            var nameLength = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i + 28, 2));
            if (nameLength != 13 || i + 46 + nameLength > bytes.Length ||
                !bytes.AsSpan(i + 46, nameLength).SequenceEqual("manifest.json"u8)) continue;
            bytes[i + 16] ^= 1;
            changed = true;
            break;
        }
        Assert.True(changed);
        fixture.Write("bad-crc.zip", bytes);
        var damaged = fixture.PathFor("bad-crc.zip");
        Assert.Throws<InvalidDataException>(() => BackupArchive.Verify(damaged));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(damaged, destination));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.PathFor("restore")));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("case-collision")]
    [InlineData("symlink")]
    [InlineData("reserved")]
    [InlineData("ads")]
    [InlineData("absolute")]
    public void MalformedArchivesAreRejectedBeforeRestore(string kind)
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1, 2, 3]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("save.sav")]);
        var destination = fixture.DirectoryAt("restore");
        // Even a defective absolute-path implementation can only reach this fictional file.
        var absolute = fixture.FileAt("escape.sav").Replace('\\', '/');
        string? unsafeName = kind switch
        {
            "reserved" => "CON.txt",
            "ads" => "save.sav:stream",
            "absolute" => absolute,
            _ => null
        };
        using var memory = new MemoryStream();
        using (var input = ZipFile.OpenRead(archive))
        using (var output = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                var payload = entry.FullName.StartsWith("data/", StringComparison.Ordinal);
                var name = payload && unsafeName != null
                    ? entry.FullName[..(entry.FullName.LastIndexOf('/') + 1)] + unsafeName
                    : entry.FullName;
                var copy = output.CreateEntry(name);
                copy.ExternalAttributes = payload && kind == "symlink"
                    ? unchecked((int)(0xA1FFu << 16)) : entry.ExternalAttributes;
                using (var target = copy.Open())
                using (var source = entry.Open())
                {
                    if (entry.FullName == "manifest.json" && unsafeName != null)
                    {
                        var json = System.Text.Json.Nodes.JsonNode.Parse(source)!;
                        json["entries"]![0]!["path"] = unsafeName;
                        System.Text.Json.JsonSerializer.Serialize(target, json);
                    }
                    else source.CopyTo(target);
                }
                if (payload && kind is "duplicate" or "case-collision")
                {
                    using var duplicate = output.CreateEntry(kind == "duplicate" ? name : name.ToUpperInvariant()).Open();
                    using var source = entry.Open();
                    source.CopyTo(duplicate);
                }
            }
        }
        fixture.Write("malformed.zip", memory.ToArray());
        var malformed = fixture.PathFor("malformed.zip");
        // Verify first so no unvalidated path can be used for a restore.
        Assert.Throws<InvalidDataException>(() => BackupArchive.Verify(malformed));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(malformed, destination));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.PathFor("restore")));
        Assert.False(File.Exists(fixture.PathFor("escape.sav")));
    }

    [Fact]
    public void RedirectAncestorIsRejectedBeforeProbingItsChildren()
    {
        var redirect = Path.Combine(@"C:\fictional", "redirect");
        var child = Path.Combine(redirect, "child", "save.sav");
        var probed = new List<string>();
        FileAttributes Attributes(string path)
        {
            probed.Add(path);
            return string.Equals(path, redirect, StringComparison.OrdinalIgnoreCase)
                ? FileAttributes.Directory | FileAttributes.ReparsePoint : FileAttributes.Directory;
        }
        Assert.Throws<IOException>(() => BackupArchive.CheckAncestors(child, true, Attributes));
        Assert.Contains(redirect, probed);
        Assert.DoesNotContain(probed, path => path.StartsWith(redirect + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void EmptyDirectoriesSurviveRestore()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("source");
        fixture.DirectoryAt("source/empty");
        fixture.Write("source/save.sav", [1]);
        var archive = fixture.FileAt("snapshot.zip");
        var manifest = BackupArchive.Create(archive, [fixture.PathFor("source")]);
        var destination = fixture.DirectoryAt("restore");
        var preview = BackupArchive.Preview(archive, destination);
        RegisterRestorePaths(fixture, destination, preview.Select(item => item.Path));
        var emptyRelative = Path.Combine("restore", Assert.Single(manifest.Roots).Id, "empty");
        fixture.DirectoryAt(emptyRelative);
        Directory.Delete(fixture.PathFor(emptyRelative), recursive: false);
        Assert.False(Directory.Exists(fixture.PathFor(emptyRelative)));
        BackupArchive.Restore(archive, destination);
        Assert.True(Directory.Exists(fixture.PathFor(emptyRelative)));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void UnsafeManifestPathFailsBeforeRestore()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("save.sav")]);
        var destination = fixture.DirectoryAt("restore");
        using var memory = new MemoryStream();
        using (var input = ZipFile.OpenRead(archive))
        using (var output = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in input.Entries)
            {
                using var target = output.CreateEntry(entry.FullName).Open();
                using var source = entry.Open();
                if (entry.FullName == "manifest.json")
                {
                    var json = System.Text.Json.Nodes.JsonNode.Parse(source)!;
                    json["entries"]![0]!["path"] = "../escape";
                    System.Text.Json.JsonSerializer.Serialize(target, json);
                }
                else source.CopyTo(target);
            }
        }
        fixture.Write("unsafe.zip", memory.ToArray());
        var unsafeArchive = fixture.PathFor("unsafe.zip");
        Assert.Throws<InvalidDataException>(() => BackupArchive.Verify(unsafeArchive));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(unsafeArchive, destination));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.PathFor("restore")));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void LockedSourceFailsTheWholeVersion()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("one.sav", [1]);
        fixture.Write("two.sav", [2]);
        var archive = fixture.FileAt("snapshot.zip");
        using (var lockFile = new FileStream(fixture.PathFor("two.sav"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => BackupArchive.Create(archive,
                [fixture.PathFor("one.sav"), fixture.PathFor("two.sav")]));
        Assert.False(File.Exists(fixture.PathFor("snapshot.zip")));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void StandaloneArchiveRestoresDistinctCopiesAndCacheSave()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("first");
        fixture.DirectoryAt("first/Cache");
        fixture.DirectoryAt("second");
        var contents = new Dictionary<string, byte[]>
        {
            ["first/same.sav"] = [1, 2, 3],
            ["second/same.sav"] = [1, 2, 3],
            ["first/Cache/slot.sav"] = [9, 8, 7],
            ["first/世界.txt"] = Encoding.UTF8.GetBytes("fictional Unicode"),
            ["second/empty.txt"] = []
        };
        foreach (var (path, bytes) in contents) fixture.Write(path, bytes);
        var archive = fixture.FileAt("snapshot.zip");
        var manifest = BackupArchive.Create(archive,
            [fixture.PathFor("first"), fixture.PathFor("second"), fixture.PathFor("first/Cache/slot.sav")]);
        Assert.Equal(2, manifest.Roots.Count);
        Assert.Equal(contents.Count, manifest.Entries.Count(e => !e.IsDirectory));
        Assert.Equal(manifest.SnapshotId, BackupArchive.Inspect(archive).SnapshotId);
        Assert.Equal(manifest.SnapshotId, BackupArchive.Verify(archive).SnapshotId);
        using (var zip = ZipFile.OpenRead(archive))
        {
            Assert.NotNull(zip.GetEntry("manifest.json"));
            Assert.All(zip.Entries, entry => Assert.False(Path.IsPathRooted(entry.FullName)));
        }

        // Remove only registered fictional files after rechecking their boundaries.
        foreach (var path in contents.Keys) File.Delete(fixture.PathFor(path));
        Assert.Equal(manifest.SnapshotId, BackupArchive.Inspect(archive).SnapshotId);
        Assert.Equal(manifest.SnapshotId, BackupArchive.Verify(archive).SnapshotId);
        var destination = fixture.DirectoryAt("restore");
        var preview = BackupArchive.Preview(archive, destination);
        Assert.All(preview, item => Assert.False(item.Exists));
        RegisterRestorePaths(fixture, destination, preview.Select(item => item.Path));
        BackupArchive.Restore(archive, destination);
        foreach (var (path, bytes) in contents)
        {
            var split = path.IndexOf('/');
            var sourceRoot = fixture.PathFor(path[..split]);
            var root = Assert.Single(manifest.Roots, r => r.SourcePath == sourceRoot ||
                sourceRoot.EndsWith(r.SourcePath.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase));
            var restored = Path.Combine(destination, root.Id, path[(split + 1)..].Replace('/', Path.DirectorySeparatorChar));
            Assert.Equal(bytes, File.ReadAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, restored))));
        }
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void ExistingDestinationIsPreservedWhenSkippingConflicts()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("source");
        fixture.Write("source/save.sav", [1, 2]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("source")]);
        var destination = fixture.DirectoryAt("restore");
        var preview = BackupArchive.Preview(archive, destination);
        var item = Assert.Single(preview);
        RegisterRestorePaths(fixture, destination, [item.Path]);
        File.WriteAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, item.Path)), [7, 7]);
        Assert.True(Assert.Single(BackupArchive.Preview(archive, destination)).Exists);
        BackupArchive.Restore(archive, destination, skipExisting: true);
        Assert.Equal(new byte[] { 7, 7 }, File.ReadAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, item.Path))));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void CorruptPayloadAndTraversalFailBeforeDestinationWrites()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1, 2, 3]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("save.sav")]);
        var destination = fixture.DirectoryAt("restore");
        foreach (var traversal in new[] { false, true })
        {
            using var memory = new MemoryStream();
            using (var input = ZipFile.OpenRead(archive))
            using (var output = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var entry in input.Entries)
                {
                    var copy = output.CreateEntry(entry.FullName);
                    using var target = copy.Open();
                    if (!traversal && entry.FullName.StartsWith("data/", StringComparison.Ordinal) &&
                        !entry.FullName.EndsWith('/')) target.Write([4, 5, 6]);
                    else { using var source = entry.Open(); source.CopyTo(target); }
                }
                if (traversal) { using var target = output.CreateEntry("../escape").Open(); target.WriteByte(1); }
            }
            var damagedName = traversal ? "traversal.zip" : "corrupt.zip";
            fixture.Write(damagedName, memory.ToArray());
            var damaged = fixture.PathFor(damagedName);
            Assert.Throws<InvalidDataException>(() => BackupArchive.Verify(damaged));
            Assert.Throws<InvalidDataException>(() => BackupArchive.Restore(damaged, destination));
            Assert.Empty(Directory.EnumerateFileSystemEntries(destination));
        }
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void FailedCreationPreservesEarlierVersion()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("save.sav", [1, 2, 3]);
        var previous = fixture.FileAt("previous.zip");
        BackupArchive.Create(previous, [fixture.PathFor("save.sav")]);
        var original = File.ReadAllBytes(previous);
        var next = fixture.FileAt("next.zip");
        Assert.ThrowsAny<IOException>(() => BackupArchive.Create(next,
            [fixture.PathFor("save.sav"), fixture.PathFor("missing.sav")]));
        Assert.False(File.Exists(next));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => BackupArchive.Create(next,
            [fixture.PathFor("save.sav")], cancellation.Token));
        Assert.False(File.Exists(next));
        Assert.Equal(original, File.ReadAllBytes(previous));
        Assert.NotNull(BackupArchive.Verify(previous));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void ConflictsStopOrdinaryRestoreBeforeAnyNewFileIsWritten()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("source");
        fixture.Write("source/one.sav", [1]);
        fixture.Write("source/two.sav", [2]);
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("source")]);
        var destination = fixture.DirectoryAt("restore");
        var preview = BackupArchive.Preview(archive, destination);
        Assert.Equal(2, preview.Count);
        RegisterRestorePaths(fixture, destination, preview.Select(item => item.Path));
        var existing = fixture.PathFor(Path.GetRelativePath(fixture.Root, preview[0].Path));
        var absent = fixture.PathFor(Path.GetRelativePath(fixture.Root, preview[1].Path));
        File.WriteAllBytes(existing, [9]);
        Assert.Single(BackupArchive.Preview(archive, destination), item => item.Exists);
        var error = Record.Exception(() => BackupArchive.Restore(archive, destination));
        Assert.IsType<IOException>(error);
        Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, existing))));
        Assert.False(File.Exists(fixture.PathFor(Path.GetRelativePath(fixture.Root, absent))));
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void OutputInsideSelectionAndExistingArchiveAreRejected()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("source");
        fixture.Write("source/save.sav", [1]);
        var inside = fixture.FileAt("source/snapshot.zip");
        Assert.Throws<IOException>(() => BackupArchive.Create(inside, [fixture.PathFor("source")]));
        Assert.False(File.Exists(fixture.PathFor("source/snapshot.zip")));
        var archive = fixture.FileAt("snapshot.zip");
        BackupArchive.Create(archive, [fixture.PathFor("source")]);
        var original = File.ReadAllBytes(fixture.PathFor("snapshot.zip"));
        Assert.Throws<IOException>(() => BackupArchive.Create(archive, [fixture.PathFor("source/save.sav")]));
        Assert.Equal(original, File.ReadAllBytes(fixture.PathFor("snapshot.zip")));
    }
    // Register the exact fictional output paths for nonrecursive fixture cleanup.
    internal static void RegisterRestorePaths(ConfinedFixture fixture, string destination, IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            var relative = Path.GetRelativePath(fixture.Root, path);
            var full = fixture.PathFor(relative);
            Assert.StartsWith(destination + Path.DirectorySeparatorChar, full, StringComparison.OrdinalIgnoreCase);
            var parent = Path.GetDirectoryName(relative);
            if (parent != null)
            {
                var current = "";
                foreach (var part in parent.Split(Path.DirectorySeparatorChar))
                {
                    current = Path.Combine(current, part);
                    if (!Directory.Exists(fixture.PathFor(current))) fixture.DirectoryAt(current);
                }
            }
            fixture.FileAt(relative);
        }
    }
}

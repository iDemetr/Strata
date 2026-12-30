using System;
using System.IO;
using System.Linq;
using System.Text;
using CORE.Helpers;
using CORE.History;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SnapshotCommitTests
{
    [Fact]
    public void MoveRetriesUntilReaderReleasesDestinationOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new ConfinedFixture();
        fixture.Write("snapshot.json", Bytes("old snapshot"));
        fixture.Write("pending.json", Bytes("new snapshot"));
        var path = fixture.PathFor("snapshot.json");
        var temp = fixture.PathFor("pending.json");
        using var reader = File.OpenRead(path);
        var waits = 0;
        var validations = 0;

        SnapshotCommit.Move(temp, path, true, () => validations++, _ =>
        {
            waits++;
            Assert.Equal(Bytes("old snapshot"), File.ReadAllBytes(path));
            reader.Dispose();
        });

        Assert.Equal(1, waits);
        Assert.Equal(2, validations);
        Assert.Equal(Bytes("new snapshot"), File.ReadAllBytes(path));
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public void PermanentReaderExhaustsRetriesWithoutChangingDestinationOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new ConfinedFixture();
        fixture.Write("snapshot.json", Bytes("old snapshot"));
        fixture.Write("pending.json", Bytes("new snapshot"));
        var path = fixture.PathFor("snapshot.json");
        var temp = fixture.PathFor("pending.json");
        using var reader = File.OpenRead(path);
        var waits = 0;
        var validations = 0;

        AssertAccessFailure(Record.Exception(() =>
            SnapshotCommit.Move(temp, path, true, () => validations++, _ => waits++)));

        Assert.Equal(5, waits);
        Assert.Equal(6, validations);
        Assert.Equal(Bytes("old snapshot"), File.ReadAllBytes(path));
        Assert.Equal(Bytes("new snapshot"), File.ReadAllBytes(temp));
    }

    [Fact]
    public void ValidationFailureAfterWaitAbortsReplacementOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new ConfinedFixture();
        fixture.Write("snapshot.json", Bytes("old snapshot"));
        fixture.Write("pending.json", Bytes("new snapshot"));
        var path = fixture.PathFor("snapshot.json");
        var temp = fixture.PathFor("pending.json");
        using var reader = File.OpenRead(path);
        var waits = 0;
        var validations = 0;

        Assert.Throws<InvalidOperationException>(() => SnapshotCommit.Move(temp, path, true, () =>
        {
            if (++validations == 2) throw new InvalidOperationException("Snapshot changed.");
        }, _ =>
        {
            waits++;
            reader.Dispose();
        }));

        Assert.Equal(1, waits);
        Assert.Equal(2, validations);
        Assert.Equal(Bytes("old snapshot"), File.ReadAllBytes(path));
        Assert.Equal(Bytes("new snapshot"), File.ReadAllBytes(temp));
    }

    [Fact]
    public void CreateOnlyMoveDoesNotRetryAnExistingDestination()
    {
        using var fixture = new ConfinedFixture();
        fixture.Write("snapshot.json", Bytes("old snapshot"));
        fixture.Write("pending.json", Bytes("new snapshot"));
        var path = fixture.PathFor("snapshot.json");
        var temp = fixture.PathFor("pending.json");
        var waits = 0;
        var validations = 0;

        Assert.ThrowsAny<IOException>(() => SnapshotCommit.Move(temp, path, false,
            () => validations++, _ => waits++));

        Assert.Equal(0, waits);
        Assert.Equal(1, validations);
        Assert.Equal(Bytes("old snapshot"), File.ReadAllBytes(path));
        Assert.Equal(Bytes("new snapshot"), File.ReadAllBytes(temp));
    }

    [Fact]
    public void CatalogEditFailsWhileLockedAndSucceedsAfterReleaseOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.Write("apps/InkPad/InkPad.exe", Bytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        var original = File.ReadAllBytes(catalog);

        using (File.OpenRead(catalog))
        {
            AssertAccessFailure(Record.Exception(() =>
                CatalogStore.Edit(catalog, entry.Id, new(DisplayName: "Edited editor"))));
            Assert.Equal(original, File.ReadAllBytes(catalog));
            Assert.Null(CatalogStore.Read(catalog).Single(e => e.Id == entry.Id).DisplayName);
        }

        CatalogStore.Edit(catalog, entry.Id, new(DisplayName: "Edited editor"));
        Assert.Equal("Edited editor", CatalogStore.Read(catalog).Single(e => e.Id == entry.Id).DisplayName);
    }

    [Fact]
    public void PassportAssociationFailsWhileLockedAndSucceedsAfterReleaseOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("apps");
        fixture.DirectoryAt("apps/InkPad");
        fixture.Write("apps/InkPad/InkPad.exe", Bytes("fictional editor"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        CatalogStore.Initialize(catalog);
        var entry = CatalogStore.Add(catalog, fixture.PathFor("apps/InkPad"), "InkPad.exe");
        CollectionHistory.Update(fixture.PathFor("apps"), history, catalog);
        var original = File.ReadAllBytes(history);

        void Associate() => CollectionHistory.AddPassportAssociation(history, entry.Id, "Registry",
            "FictionalRegistryReference", "Operator evidence", true);

        using (File.OpenRead(history))
        {
            AssertAccessFailure(Record.Exception(Associate));
            Assert.Equal(original, File.ReadAllBytes(history));
            Assert.Empty(CollectionHistory.ShowPassport(history, entry.Id).Associations);
        }

        Associate();
        var association = Assert.Single(CollectionHistory.ShowPassport(history, entry.Id).Associations);
        Assert.Equal("FictionalRegistryReference", association.Reference);
    }

    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    private static void AssertAccessFailure(Exception? error) =>
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString() ?? "No exception.");
}

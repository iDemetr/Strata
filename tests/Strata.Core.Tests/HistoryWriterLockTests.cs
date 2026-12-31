using System;
using System.IO;
using CORE.History;
using Xunit;

namespace Strata.Core.Tests;

public sealed class HistoryWriterLockTests
{
    [Fact]
    public void BriefAccessDenialCanRecoverBeforeTheMutationStarts()
    {
        var attempts = 0;
        using var gate = CollectionHistory.AcquireWriterLock(() =>
            ++attempts == 1 ? throw new UnauthorizedAccessException() : new MemoryStream());
        Assert.Equal(2, attempts);
        Assert.True(gate.CanWrite);
    }

    [Fact]
    public void PersistentDenialAndOtherErrorsPropagate()
    {
        var attempts = 0;
        var denied = new UnauthorizedAccessException();
        Assert.Same(denied, Assert.Throws<UnauthorizedAccessException>(() =>
            CollectionHistory.AcquireWriterLock(() => { attempts++; throw denied; })));
        Assert.Equal(4, attempts);
        attempts = 0;
        Assert.Throws<IOException>(() =>
            CollectionHistory.AcquireWriterLock(() => { attempts++; throw new IOException(); }));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void ExistingLockAndSavedSnapshotRemainUntouched()
    {
        using var fixture = new ConfinedFixture();
        var apps = fixture.DirectoryAt("apps");
        var history = fixture.FileAt("history.json");
        fixture.Write("history.json.lock", [42]);
        fixture.Write("history.json", [17]);
        Assert.ThrowsAny<IOException>(() => CollectionHistory.UpdateRootsForTest([apps], history,
            _ => throw new InvalidOperationException("The locked history must not be scanned.")));
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(fixture.PathFor("history.json.lock")));
        Assert.Equal(new byte[] { 17 }, File.ReadAllBytes(history));
    }
}

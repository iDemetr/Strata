using System;
using CORE.History;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PassportTests
{
    [Fact]
    public void ConfirmedIdentitySurvivesRelinkButTentativeIdentityDoesNot()
    {
        Assert.Equal(CollectionHistory.PassportKey("copy-a", "one", "old"),
            CollectionHistory.PassportKey("copy-a", "two", "new"));
        Assert.NotEqual(CollectionHistory.PassportKey(null, "one", "old"),
            CollectionHistory.PassportKey(null, "one", "new"));
        Assert.NotEqual(CollectionHistory.PassportKey(null, "one", "old"),
            CollectionHistory.PassportKey(null, "two", "old"));
        Assert.NotEqual(CollectionHistory.PassportKey("copy-a", "one", "old"),
            CollectionHistory.PassportKey("copy-b", "one", "old"));
    }

    [Fact]
    public void MutationsRequireConfirmationBeforeAccessingHistory()
    {
        Assert.Throws<ArgumentException>(() => CollectionHistory.DeletePassport("unused", Guid.NewGuid(), false));
        Assert.Throws<ArgumentException>(() => CollectionHistory.AddPassportAssociation(
            "unused", Guid.NewGuid(), "Shortcut", "fictional", "user evidence", false));
    }

    [Fact]
    public void VersionChangesRequireConfirmedCopyAndTwoObservedVersions()
    {
        var date = DateTimeOffset.UnixEpoch.AddDays(1);
        var old = new PassportObservation(DateTimeOffset.UnixEpoch, "copy", "1.0", [], []);
        var current = new PassportObservation(date, "copy", "2.0", [], []);
        var change = Assert.Single(CollectionHistory.ConfirmedPassportChanges(old, current, true));
        Assert.Equal("ObservedVersionChanged", change.Kind);
        Assert.Equal("1.0", change.Previous);
        Assert.Equal("2.0", change.Current);
        Assert.Equal(date, change.ObservedUtc);
        Assert.Empty(CollectionHistory.ConfirmedPassportChanges(old, current, false));
        Assert.Empty(CollectionHistory.ConfirmedPassportChanges(old with { Version = null }, current, true));
    }
}

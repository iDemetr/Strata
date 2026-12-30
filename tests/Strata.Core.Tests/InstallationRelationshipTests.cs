using System.Text.Json;
using CORE.History;
using Xunit;
using static CORE.History.CollectionHistory;

namespace Strata.Core.Tests;

public sealed class InstallationRelationshipTests
{
    private const string Root = @"Q:\Fiction";
    private static HistoryFile Empty() => new(1, Root, []);

    private static InstallationObservation Copy(string path, char fingerprint = 'A')
    {
        var id = Guid.NewGuid().ToString("N");
        var location = Path.Combine(Root, path);
        return new(id, Path.GetFileName(location), "Application", [location], [])
        {
            CatalogId = id,
            PhysicalPath = location,
            MainExecutable = Path.Combine(location, "App.exe"),
            SelectedSha256 = new string(fingerprint, 64)
        };
    }

    private static Guid Id(InstallationObservation copy) => Guid.Parse(copy.Id);

    private static HistoryFile Capture(HistoryFile history, params InstallationObservation[] items)
    {
        history.Snapshots.Add(new(DateTimeOffset.UnixEpoch.AddDays(history.Snapshots.Count),
            items.Select(i => i.PhysicalPath!).ToArray(), items));
        var result = ApplyPassports(history);
        ValidateRelationships(result);
        return result;
    }

    [Fact]
    public void EmbeddedAndStandaloneCopiesRemainDistinctAndProximityDoesNotProveUse()
    {
        var host = Copy("Shell");
        var engine = Copy(@"Shell\Engine", 'B');
        var second = Copy(@"Other\Engine", 'B');
        var standalone = Copy("Engine", 'C');
        var neighbor = Copy(@"ShellTools\Utility", 'D');
        var history = Capture(Empty(), host, engine, second, standalone, neighbor);
        Assert.Equal(5, history.Passports.Count);
        var edges = Relationships(history);
        Assert.Equal(2, edges.Length);
        var contains = Assert.Single(edges, e => e.Kind == RelationshipKind.Contains);
        Assert.Equal((Id(host), Id(engine)), (contains.FromId, contains.ToId));
        Assert.Equal(RelationshipStatus.Observed, contains.Status);
        Assert.Equal("Engine", contains.Evidence);
        Assert.Equal(DateTimeOffset.UnixEpoch, contains.ObservedUtc);
        var duplicate = Assert.Single(edges, e => e.Kind == RelationshipKind.PossibleDuplicate);
        Assert.Equal(RelationshipStatus.Hypothesis, duplicate.Status);
        Assert.True(new[] { duplicate.FromId, duplicate.ToId }.ToHashSet().SetEquals([Id(engine), Id(second)]));
    }

    [Fact]
    public void SharedToolsDistributionAndConflictingClaimsRemainSeparate()
    {
        var a = Copy("One");
        var b = Copy("Two", 'B');
        var shared = Copy("Tool", 'C');
        var history = Capture(Empty(), a, b, shared);
        Assert.Empty(Relationships(history));
        RecordRelationship(history, Id(a), Id(b), RelationshipKind.Distributes, "package", "supplies Two", false);
        foreach (var item in new[] { a, b })
            RecordRelationship(history, Id(item), Id(shared), RelationshipKind.Uses, "manifest", "requires Tool", false);
        RecordRelationship(history, Id(a), Id(shared), RelationshipKind.Uses, "operator", "wrong Tool", true);
        var restored = JsonSerializer.Deserialize<HistoryFile>(JsonSerializer.Serialize(history))!;
        ValidateRelationships(restored);
        var edges = Relationships(restored);
        Assert.Equal(4, edges.Length);
        Assert.Equal(RelationshipKind.Distributes, Assert.Single(edges, e => e.ToId == Id(b)).Kind);
        Assert.Equal(2, edges.Count(e => e.IsContested));
        Assert.Equal("operator", Assert.Single(edges, e => e.Status == RelationshipStatus.Disputed).Source);
        Assert.False(Assert.Single(edges, e => e.FromId == Id(b)).IsContested);
    }

    [Fact]
    public void ChildPassportAndEvidenceSurviveAbsenceWithoutTransferringToReplacement()
    {
        var game = Copy("Game");
        var server = Copy(@"Game\Server", 'B');
        var history = Capture(Empty(), game, server);
        RecordRelationship(history, Id(server), Id(game), RelationshipKind.ChildOf, "operator", "game server", false);
        history = Capture(history, game);
        var old = Assert.Single(history.Passports, p => p.Id == Id(server));
        Assert.False(old.InLatestSnapshot);
        Assert.Equal(DateTimeOffset.UnixEpoch, old.LastSeenUtc);
        Assert.Throws<InvalidOperationException>(() =>
            RecordRelationship(history, Id(server), Id(game), RelationshipKind.Uses, "x", "y", false));
        var replacement = Copy(@"Game\Server", 'C');
        history = Capture(history, game, replacement);
        Assert.Equal(3, history.Passports.Count);
        Assert.Single(history.Passports, p => p.Id == Id(replacement) && p.InLatestSnapshot);
        var child = Assert.Single(Relationships(history), e => e.Kind == RelationshipKind.ChildOf);
        Assert.Equal((1, Id(server)), (child.SnapshotNumber, child.FromId));
        var current = Assert.Single(Relationships(history), e => e.SnapshotNumber == 3);
        Assert.Equal((RelationshipKind.Contains, Id(replacement)), (current.Kind, current.ToId));
    }

    [Fact]
    public void RelinkKeepsEarlierContainmentAndDeletionDoesNotResurrectEdges()
    {
        var suite = Copy("Suite");
        var archive = Copy(@"Suite\Archive", 'B');
        var utility = Copy(@"Suite\Utility", 'C');
        var history = Capture(Empty(), suite, archive, utility);
        var relinked = Copy("Archive", 'B') with { CatalogId = archive.CatalogId, Id = archive.Id };
        history = Capture(history, suite, relinked, utility);
        var passport = Assert.Single(history.Passports, p => p.Id == Id(archive));
        Assert.Equal("CatalogPathChanged", Assert.Single(passport.ConfirmedChanges).Kind);
        Assert.Equal(1, Assert.Single(Relationships(history), e => e.ToId == Id(archive)).SnapshotNumber);
        RemovePassport(history, Id(archive));
        history = Capture(history, suite, archive, utility);
        Assert.DoesNotContain(history.Passports, p => p.Id == Id(archive));
        Assert.Equal(3, Relationships(history).Length);
        Assert.All(Relationships(history), e => Assert.Equal(Id(utility), e.ToId));
    }

    [Fact]
    public void LegacySnapshotsDoNotGainEdgesAndInvalidReferencesAreRejected()
    {
        var legacy = JsonSerializer.Deserialize<HistoryFile>("""
            {"Version":1,"Root":"Q:\\Fiction","Snapshots":[]}
            """)!;
        var host = Copy("Shell");
        var tool = Copy(@"Shell\Tool", 'B');
        var history = Capture(legacy, host with { SelectedSha256 = null }, tool);
        Assert.Empty(Relationships(history));
        history = Capture(history, host, tool);
        var original = Assert.Single(Relationships(history));
        Assert.Equal(2, original.SnapshotNumber);
        foreach (var bad in new[]
        {
            original with { ToId = Guid.NewGuid() }, original with { ToId = original.FromId },
            original with { SnapshotNumber = 1 }, original with { Evidence = "elsewhere" },
            original with { Kind = RelationshipKind.PossibleDuplicate, Status = RelationshipStatus.Confirmed }
        })
            Assert.Throws<InvalidDataException>(() => ValidateRelationships(history with { Relationships = [bad] }));
    }
}

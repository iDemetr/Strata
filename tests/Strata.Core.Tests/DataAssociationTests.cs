using CORE.Indexing;
using CORE.Library;
using CORE.Entities;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DataAssociationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);
    private static IndexEntry File(string path, IndexMetadata? metadata = null, bool stale = false) =>
        new(path, false, Now, Now, stale, 42) { Metadata = metadata };

    [Fact]
    public void ContextAndMetadataLinkWithoutCatalogButLookalikesDoNot()
    {
        var index = new PathIndexDocument(1, [@"Q:\Games", @"R:\Users", @"R:\Other"],
        [
            File(@"Q:\Games\Nova\nova.exe", new(new("Nova", "Aster", "nova.exe", null, null), null, null)),
            File(@"R:\Users\Fiction\AppData\Local\Aster\Nova\Cache\slot.sav"),
            File(@"R:\Other\Nova\slot.sav"),
            File(@"R:\Users\Fiction\AppData\Local\Other\Nova\slot.sav")
        ], [], Now);
        var result = DataAssociations.Build(index);
        var link = Assert.Single(result.Associations, a => a.Kind == "Usage");
        Assert.Equal(@"R:\Users\Fiction\AppData\Local\Aster\Nova", link.Path);
        Assert.Equal("CandidateOnly", link.Status);
        Assert.Contains(@"Q:\Games\Nova\nova.exe", link.Reason);
        var report = PathIndex.DiscoverDataFiles(index, CORE.Modules.ModuleRegistry.CreateBundled(), installationId: link.InstallationId);
        var file = Assert.Single(report.Files);
        Assert.EndsWith("slot.sav", file.Path);
        Assert.Contains(file.Associations, a => a.InstallationId == link.InstallationId);
    }

    [Fact]
    public void DuplicateExecutableCopiesRemainSeparateCandidates()
    {
        var pe = new IndexMetadata(new("Nova", "Aster", "nova.exe", null, null), null, null);
        var index = new PathIndexDocument(1, [@"Q:\Games", @"R:\Users"],
        [
            File(@"Q:\Games\Nova\nova.exe", pe),
            File(@"Q:\Backup\Nova\nova.exe", pe),
            File(@"R:\Users\Fiction\AppData\Local\Aster\Nova\SaveGames\slot.sav", stale: true)
        ], [], Now);
        var result = DataAssociations.Build(index);
        Assert.Equal(2, result.Associations.Where(a => a.Kind == "Usage").Select(a => a.InstallationId).Distinct().Count());
        Assert.All(result.Associations.Where(a => a.Kind == "Usage"), a => Assert.Equal("StaleCandidate", a.Status));
    }

    [Fact]
    public void ExplicitSharedSelectionKeepsBothCopies()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var loc = new SelectedLocation(Guid.NewGuid(), "Directory", @"R:\Projects\Work");
        var selections = new UserSelections([loc], [new(Guid.NewGuid(), "Work", [loc.Id], [a, b], Now)]);
        var index = new PathIndexDocument(1, [], [], [], Now);
        var result = DataAssociations.Build(index, selections: selections);
        Assert.Equal(2, result.Associations.Length);
        Assert.All(result.Associations, link => Assert.Equal("UserSelection", link.Source));
    }

    [Fact]
    public void HistoricalPassportCanFilterWithoutCatalog()
    {
        var path = @"R:\Archive\Nova";
        var file = Path.Combine(path, "slot.sav");
        var index = new PathIndexDocument(1, [@"R:\Archive"], [File(file)], [], Now);
        var observation = new CORE.History.PassportObservation(Now, @"Q:\Games\Nova", null, [],
            [new CatalogFolder(path, "Save")]);
        var passport = new CORE.History.InstallationPassport(Guid.NewGuid(), "observation", null, "Nova", Now, false,
            [observation], []);
        var result = PathIndex.DiscoverDataFiles(index, CORE.Modules.ModuleRegistry.CreateBundled(),
            installationId: "passport:" + passport.Id.ToString("N"), passports: [passport]);
        var selected = Assert.Single(result.Files);
        Assert.Equal(file, selected.Path);
        var link = Assert.Single(selected.Associations);
        Assert.Equal("Historical", link.Status);
        Assert.Equal("Nova", link.Name);
    }

    [Fact]
    public void ProductAndPublisherCanCorroborateGenericExecutable()
    {
        var index = new PathIndexDocument(1, [@"Q:\Games", @"R:\Users"],
        [
            File(@"Q:\Games\Nova\game.exe", new(new("Nova", "Aster", "game.exe", null, null), null, null)),
            File(@"R:\Users\Fiction\AppData\Local\Aster\Nova\slot.sav"),
            File(@"R:\Users\Fiction\AppData\Local\Other\Nova\slot.sav")
        ], [], Now);
        var link = Assert.Single(DataAssociations.Build(index).Associations, a => a.Kind == "Usage");
        Assert.Equal(@"R:\Users\Fiction\AppData\Local\Aster\Nova", link.Path);
    }

    [Fact]
    public void ProfileSettingsWithoutSaveAreRecognized()
    {
        var path = @"R:\Users\Fiction\Documents\My Games\Nova\Profiles\settings.json";
        var index = new PathIndexDocument(1, [@"Q:\Games", @"R:\Users"],
        [
            File(@"Q:\Games\Nova\game.exe", new(new("Nova", "Aster", "game.exe", null, null), null, null)),
            File(path)
        ], [], Now);
        var report = PathIndex.DiscoverDataFiles(index, CORE.Modules.ModuleRegistry.CreateBundled());
        var file = Assert.Single(report.Files, f => f.Path == path);
        Assert.Contains(file.Roles, r => r == "Settings");
        Assert.Contains(file.Associations, a => a.Kind == "Usage");
    }

    [Fact]
    public void CatalogBridgeKeepsPublisherAndRejectsChangedSource()
    {
        const string exe = @"Q:\Games\Nova\game.exe";
        const string data = @"R:\Users\Fiction\AppData\Local\Aster\Nova\slot.sav";
        const string manifest = @"Q:\Games\Nova\manifest.json";
        var copyId = Guid.NewGuid();
        var copy = new CatalogEntry(copyId, @"Q:\Games\Nova", "game.exe", new string('A', 64),
            "Nova", null, null, [], false, false);
        var index = new PathIndexDocument(1, [@"Q:\Games", @"R:\Users"],
        [
            File(exe, new(new("Nova", "Aster", "game.exe", null, null), null, null)),
            File(data), File(manifest)
        ], [], Now);
        var evidence = new ProductDataEvidence([new("nova", "Nova", exe, 42, Now)],
            [new(data, "nova", "Usage", "Manifest", Now, data, "Observed", manifest, 99, Now)]);
        var report = PathIndex.DiscoverDataFiles(index, CORE.Modules.ModuleRegistry.CreateBundled(),
            catalog: new ProductCatalog([], [copy]), evidence: evidence,
            installationId: "copy:" + copyId.ToString("N"));
        var file = Assert.Single(report.Files, f => f.Path == data);
        Assert.Contains(file.Associations, a => a.InstallationId == "copy:" + copyId.ToString("N"));
        Assert.Contains(file.Associations, a => a.Source == "Manifest" && a.Status == "SourceChanged");
    }
}

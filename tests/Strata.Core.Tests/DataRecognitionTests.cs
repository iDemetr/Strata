using CORE.Entities;
using CORE.Backup;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DataRecognitionTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);

    private sealed class FutureDetector(string copyId, string path) : StrataModule("future", "Future detector",
        ModuleKind.Recognition, "Fictional detector"), IEntityDetector
    {
        public IEnumerable<string> ObservationScopes(string installationId) => [path];
        public IEnumerable<EntityProposal> Detect(EntityGraph observations)
        {
            var file = observations.Nodes.Values.Single(n => n.Resource?.Location == path);
            yield return new("group", "future.group", "Future data", [file.Id], path, "Fixture evidence")
            {
                Links = [new(copyId, Relation.Usage)]
            };
        }
    }

    [Fact]
    public void ExistingGraphPreservesRoleAndLinkButCopyDoesNotSelectAssociatedData()
    {
        const string root = @"Q:\Fiction";
        const string exe = root + @"\game.exe";
        const string cache = root + @"\Cache";
        const string save = cache + @"\slot.sav";
        var index = new PathIndexDocument(1, [root],
            [new(root, true, null, Time, false), new(exe, false, Time, Time, false, 1),
             new(cache, true, null, Time, false), new(save, false, Time, Time, false, 3)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), root, "game.exe", new string('A', 64),
            "Fiction Game", null, null, [], false, false);
        var folder = new SelectedLocation(Guid.NewGuid(), "Directory", cache);
        var file = new SelectedLocation(Guid.NewGuid(), "File", save);
        var set = new DataSet(Guid.NewGuid(), "Game saves", [folder.Id, file.Id], [copy.Id], Time);
        var evidence = new ProductDataEvidence([new("game", "fiction", exe, 1, Time)], [],
            [new("game", cache, ".sav", "Cache", "Manifest", Time)]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, new([folder, file], [set]),
            new([], [copy]), evidence);
        Assert.Contains(graph.Links, l => l.From == set.EntityId && l.To == $"copy:{copy.Id:N}" &&
            l.Kind == Relation.Associated);
        Assert.Empty(graph.Select($"copy:{copy.Id:N}").Items);
        var selected = graph.Select(set.EntityId);
        var item = Assert.Single(selected.Items, n => n.Resource?.Location == save);
        Assert.Contains(item.Facts, f => f.Property == "Role" && f.Value == "Save");
        Assert.Contains(item.Facts, f => f.Property == "Role" && f.Value == "Cache");
        Assert.Equal(3, selected.KnownFileBytes);
    }

    [Fact]
    [Trait("Requirement", "LIFE-2")]
    public void UnknownGameSuggestionsKeepEvidenceAndExplicitSelection()
    {
        const string root = @"Q:\Games\Nebula";
        const string exe = root + @"\nebula.exe";
        const string cache = root + @"\Cache";
        const string save = cache + @"\slot.sav";
        const string settings = @"R:\Profile\Nebula\options.json";
        const string mods = @"R:\Profile\Nebula\Mods";
        const string mod = mods + @"\custom.bin";
        const string log = root + @"\session.log";
        const string temp = cache + @"\scratch.tmp";
        const string other = @"R:\Unrelated\Nebula\slot.sav";
        var index = new PathIndexDocument(1, [root, @"R:\Profile", @"R:\Unrelated"],
            [new(root, true, null, Time, false), new(exe, false, Time, Time, false, 1),
             new(cache, true, null, Time, false), new(save, false, Time, Time, false, 42),
             new(settings, false, Time, Time, false, 12), new(mods, true, null, Time, false),
             new(mod, false, Time, Time, false, 7), new(log, false, Time, Time, false, 9),
             new(temp, false, Time, Time, false, 2), new(other, false, Time, Time, false, 99)], [], Time);
        Assert.Null(index.Journal);
        var copy = new CatalogEntry(Guid.NewGuid(), root, "nebula.exe", new string('A', 64),
            "Nebula", null, null, [], false, false);
        ProductDataLink Link(string path, string scope) => new(path, "game", "Usage", "FixtureManifest",
            Time, scope, "Observed");
        var evidence = new ProductDataEvidence([new("game", "unlisted", exe, 1, Time)],
            [Link(cache, root), Link(settings, @"R:\Profile\Nebula"), Link(mods, @"R:\Profile\Nebula"),
             Link(log, root)]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [copy]), evidence: evidence);
        var report = DataRecognition.Suggest(graph, $"copy:{copy.Id:N}");
        DataSuggestion At(string path) => Assert.Single(report.Groups, g => g.Path == path);
        Assert.Contains("Save", At(save).Roles);
        Assert.Contains("CacheOrTemporaryContext", At(save).Roles);
        Assert.Equal(42, At(save).LogicalBytes);
        Assert.Contains(At(save).Sources, s => s.Source == "FixtureManifest");
        Assert.Equal("Review for backup", At(save).Recommendation);
        Assert.Contains("Modification", At(mod).Roles);
        Assert.Contains("Settings", At(settings).Roles);
        Assert.Contains(At(log).Roles, r => r is "Log" or "Logs");
        Assert.Contains(At(temp).Roles, r => r is "Temporary" or "Cache" or "CacheOrTemporaryContext");
        Assert.DoesNotContain(report.Groups, g => g.Path == other);
        var selection = DataRecognition.Choose(graph, At(save).ResourceId);
        Assert.Contains(selection.Items, n => n.Resource?.Location == save);
        Assert.DoesNotContain(selection.Items, n => n.Resource?.Location == settings);
        Assert.True(selection.Protected);
        Func<string, ResourceSelection, CancellationToken, BackupManifest> handoff = BackupArchive.Create;
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => handoff(null!, selection, cancelled.Token));
        Assert.Throws<ArgumentException>(() => DataRecognition.Choose(graph));
    }

    [Fact]
    public void SharedProjectAndIndependentCopiesRetainConflictsAndUnavailability()
    {
        const string ide1 = @"Q:\Tools\First\first.exe";
        const string ide2 = @"Q:\Tools\Second\second.exe";
        const string repo = @"R:\Work\Project";
        const string source = repo + @"\main.cs";
        const string unavailable = repo + @"\old.sav";
        const string unrelated = @"R:\Elsewhere\Project\main.cs";
        var index = new PathIndexDocument(1, [@"Q:\Tools", @"R:\Work", @"R:\Elsewhere"],
            [new(ide1, false, Time, Time, false, 1), new(ide2, false, Time, Time, false, 2),
             new(repo, true, null, Time, false), new(source, false, Time, Time, false, 15),
             new(repo + @"\.git", true, null, Time, false),
             new(unavailable, false, Time, Time, true, 4), new(unrelated, false, Time, Time, false, 15)],
            [new(unavailable, "AccessDenied")], Time);
        var a = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(ide1)!, "first.exe",
            new string('A', 64), "First", null, null, [], false, false);
        var b = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(ide2)!, "second.exe",
            new string('B', 64), "Second", null, null, [], false, false);
        var evidence = new ProductDataEvidence([new("a", "ide", ide1, 1, Time), new("b", "ide", ide2, 2, Time)],
            [new(repo, "a", "Usage", "Workspace", Time, repo, "Observed"),
             new(repo, "b", "Usage", "Workspace", Time, repo, "Conflicting")]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [a, b]), evidence: evidence);
        foreach (var copy in new[] { a, b })
        {
            var report = DataRecognition.Suggest(graph, $"copy:{copy.Id:N}");
            Assert.Contains(report.Groups, g => g.Path == repo && g.Roles.Contains("Repository"));
            var item = Assert.Single(report.Groups, g => g.Path == source);
            Assert.Contains(item.Associations, x => x.EntityId == "evidence:a");
            Assert.Contains(item.Associations, x => x.EntityId == "evidence:b");
            Assert.Contains(item.Uncertainty, x => x.Contains("conflicting", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(report.Groups, g => g.Path == unrelated);
            var stale = Assert.Single(report.Groups, g => g.Path == unavailable);
            Assert.Equal(ObservationState.Stale, stale.State);
            Assert.Contains("refresh", stale.Recommendation);
            Assert.Single(report.Gaps);
            var selection = DataRecognition.Choose(graph, item.ResourceId);
            Assert.True(selection.Protected);
            Assert.Contains(item.Uncertainty, x => x.Contains("shared", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void ProfileOutsideInstallationAndCliPicksDoNotFollowNameOrOtherCopy()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string second = @"Q:\Apps\Editor2\editor.exe";
        const string profile = @"R:\Profiles\Editor\settings.json";
        const string lookalike = @"R:\Other\Editor\settings.json";
        var index = new PathIndexDocument(1, [@"Q:\Apps", @"R:\Profiles", @"R:\Other"],
            [new(exe, false, Time, Time, false, 1), new(second, false, Time, Time, false, 2),
             new(profile, false, Time, Time, false, null), new(lookalike, false, Time, Time, false, 5)], [], Time);
        var firstCopy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe",
            new string('A', 64), "Editor", null, null, [], false, false);
        var secondCopy = firstCopy with { Id = Guid.NewGuid(), Path = Path.GetDirectoryName(second)! };
        var evidence = new ProductDataEvidence([new("first", "editor", exe, 1, Time),
            new("second", "editor", second, 2, Time)],
            [new(profile, "first", "Usage", "ProfileReference", Time, @"R:\Profiles\Editor", "Observed")]);
        var modules = ModuleRegistry.CreateBundled();
        var catalog = new ProductCatalog([], [firstCopy, secondCopy]);
        var preview = SuggestCommands.Preview(modules, index, $"copy:{firstCopy.Id:N}", evidence, catalog,
            picks: [profile]);
        var group = Assert.Single(preview.Report.Groups, g => g.Path == profile);
        Assert.Null(group.LogicalBytes);
        Assert.Contains("Settings", group.Roles);
        Assert.DoesNotContain(preview.Report.Groups, g => g.Path == lookalike);
        var selection = Assert.IsType<ResourceSelection>(preview.Selection);
        Assert.Equal(profile, Assert.Single(selection.Items).Resource!.Location);
        Assert.True(selection.Incomplete); // Unknown size is not an empty file.
        Assert.True(selection.Protected);
        Assert.Empty(SuggestCommands.Preview(modules, index, $"copy:{secondCopy.Id:N}", evidence, catalog).Report.Groups);
        Assert.Throws<ArgumentException>(() => SuggestCommands.Preview(modules, index,
            $"copy:{firstCopy.Id:N}", evidence, catalog, picks: [lookalike]));
        var saved = new SelectedLocation(Guid.NewGuid(), "File", profile);
        var set = new DataSet(Guid.NewGuid(), "Manual", [saved.Id], [firstCopy.Id], Time);
        var choices = UserSelections.Parse(new UserSelections([saved], [set]).Serialize());
        var graph = modules.BuildEntities(index, choices, catalog, evidence);
        Assert.Equal(profile, Assert.Single(graph.Select(set.EntityId).Items).Resource!.Location);
        Assert.Contains(DataRecognition.Suggest(graph, $"copy:{firstCopy.Id:N}").Groups, g => g.Path == profile);
    }

    [Fact]
    public void CatalogFolderExclusionsAndMissingEvidenceRemainVisibleWithoutOpeningTargets()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string folder = @"R:\External\Workspace";
        const string save = folder + @"\slot.sav";
        const string excluded = folder + @"\private";
        const string hidden = excluded + @"\hidden.sav";
        const string missing = @"R:\Offline\missing.sav";
        var index = new PathIndexDocument(1, [@"Q:\Apps", @"R:\External"],
            [new(exe, false, Time, Time, false, 1), new(folder, true, null, Time, false),
             new(save, false, Time, Time, false, 4), new(excluded, true, null, Time, false),
             new(hidden, false, Time, Time, false, 5)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe",
            new string('A', 64), "Editor", null, null, [], false, false)
        {
            Folders = [new(folder, "Save")],
            Exclusions = [excluded]
        };
        var evidence = new ProductDataEvidence([new("editor", "editor", exe, 1, Time)],
            [new(missing, "editor", "Usage", "ProfileReference", Time, @"R:\Offline", "Observed")]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [copy]), evidence: evidence);
        var report = DataRecognition.Suggest(graph, $"copy:{copy.Id:N}");
        Assert.Contains(report.Groups, g => g.Path == save);
        Assert.DoesNotContain(report.Groups, g => g.Path == hidden);
        var absent = Assert.Single(report.Groups, g => g.Path == missing);
        Assert.Equal(ObservationState.Unobserved, absent.State);
        Assert.Null(absent.LogicalBytes);
        Assert.Contains("refresh", absent.Recommendation);
        Assert.Contains(absent.Sources, s => s.Source == "ProfileReference");
        Assert.Throws<ArgumentException>(() => SuggestCommands.Preview(ModuleRegistry.CreateBundled(), index,
            $"copy:{copy.Id:N}", evidence, new([], [copy]), picks: [folder]));
    }

    [Fact]
    public void StaleChoiceIsRejectedByM4BeforeArchiveAccess()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string save = @"R:\Profile\slot.sav";
        var index = new PathIndexDocument(1, [@"Q:\Apps", @"R:\Profile"],
            [new(exe, false, Time, Time, false, 1), new(save, false, Time, Time, true, 5)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe",
            new string('A', 64), "Editor", null, null, [], false, false);
        var evidence = new ProductDataEvidence([new("editor", "editor", exe, 1, Time)],
            [new(save, "editor", "Usage", "ProfileReference", Time, @"R:\Profile", "Observed")]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [copy]), evidence: evidence);
        var group = Assert.Single(DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups, g => g.Path == save);
        var selection = DataRecognition.Choose(graph, group.ResourceId);
        Assert.True(selection.Incomplete);
        Func<string, ResourceSelection, CancellationToken, BackupManifest> handoff = BackupArchive.Create;
        var error = Assert.Throws<ArgumentException>(() => handoff(null!, selection, default));
        Assert.Equal("selection", error.ParamName);
    }

    [Fact]
    public void CatalogOnlyGameFindsSaveWithoutNamedRulesOrEvidence()
    {
        const string root = @"Q:\Games\Unlisted";
        const string exe = root + @"\game.exe";
        const string save = root + @"\Cache\slot.sav";
        var index = new PathIndexDocument(1, [root],
            [new(root, true, null, Time, false), new(exe, false, Time, Time, false, 1),
             new(root + @"\Cache", true, null, Time, false), new(save, false, Time, Time, false, 8)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), root, "game.exe", new string('A', 64),
            "Unlisted", null, null, [], false, false);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [copy]));
        var group = Assert.Single(DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups, g => g.Path == save);
        Assert.Contains("Save", group.Roles);
        Assert.Equal("Review for backup", group.Recommendation);
        Assert.Contains(group.Sources, s => s.Source == "InstallationContainment");
    }

    [Fact]
    public void NewDetectorUsesStandardResourceContract()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string data = @"R:\External\project.sav";
        var index = new PathIndexDocument(1, [@"Q:\Apps", @"R:\External"],
            [new(exe, false, Time, Time, false, 1), new(data, false, Time, Time, false, 6)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe",
            new string('A', 64), "Editor", null, null, [], false, false);
        var id = $"copy:{copy.Id:N}";
        var modules = ModuleRegistry.CreateBundled();
        Assert.Empty(DataRecognition.Suggest(modules.BuildEntities(index, catalog: new([], [copy])), id).Groups);
        modules.Register(new FutureDetector(id, data));
        var graph = modules.BuildEntities(index, catalog: new([], [copy]));
        var report = DataRecognition.Suggest(graph, id);
        var group = Assert.Single(report.Groups, g => g.Path == data);
        Assert.Contains(group.Sources, s => s.Source == "future");
        Assert.Equal(6, Assert.Single(report.ByRole, r => r.Role == "Save").FreshKnownBytes);
        Assert.Equal(data, Assert.Single(DataRecognition.Choose(graph, group.ResourceId).Items).Resource!.Location);
        var preview = SuggestCommands.Preview(modules, index, id, catalog: new([], [copy]), picks: [data]);
        Assert.Equal(data, Assert.Single(preview.Selection!.Items).Resource!.Location);
    }

    [Fact]
    public void RecognitionProjectionIgnoresUnrelatedRowsAndBoundsRelevantRows()
    {
        const string root = @"Q:\Games\Unlisted";
        const string exe = root + @"\game.exe";
        var copy = new CatalogEntry(Guid.NewGuid(), root, "game.exe", new string('A', 64),
            "Game", null, null, [], false, false);
        var unrelated = Enumerable.Range(0, 25001).Select(i =>
            new IndexEntry(@"R:\Other\f" + i + ".txt", false, Time, Time, false, 1));
        var index = new PathIndexDocument(1, [root, @"R:\Other"],
            [new(exe, false, Time, Time, false, 1), new(root + @"\slot.sav", false, Time, Time, false, 8),
             .. unrelated], [], Time);
        var modules = ModuleRegistry.CreateBundled();
        var graph = PathIndex.ProjectRecognitionGraph(index, $"copy:{copy.Id:N}", modules, new([], [copy]));
        Assert.Contains(DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups, g => g.Path == root + @"\slot.sav");
        var tooMany = index with { Entries = [.. index.Entries, .. Enumerable.Range(0, 25001).Select(i =>
            new IndexEntry(root + @"\f" + i + ".txt", false, Time, Time, false, 1))] };
        Assert.Throws<ArgumentException>(() => PathIndex.ProjectRecognitionGraph(tooMany, $"copy:{copy.Id:N}", modules, new([], [copy])));
    }

    [Fact]
    public void StaleAncestorCannotValidateBoundEvidenceOrChangedExecutable()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string ancestor = @"R:\Sources";
        const string source = ancestor + @"\manifest.json";
        const string target = @"R:\Profile\slot.sav";
        var index = new PathIndexDocument(1, [@"Q:\Apps", @"R:\Sources", @"R:\Profile"],
            [new(exe, false, Time, Time, false, 1), new(ancestor, true, null, Time, true),
             new(source, false, Time, Time, false, 3), new(target, false, Time, Time, false, 5)], [], Time);
        var evidence = new ProductDataEvidence([new("editor", "editor", exe, 1, Time)],
            [new(target, "editor", "Usage", "Manifest", Time, @"R:\Profile", "Observed", source, 3, Time)],
            [new("editor", @"R:\Profile", ".sav", "Settings", "Manifest", Time, source, 3, Time)]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, evidence: evidence);
        var item = graph.Nodes.Values.Single(n => n.Resource?.Location == target);
        Assert.DoesNotContain(item.Facts, f => f.Property == "Role" && f.Value == "Settings" && f.Evidence.Status == "CandidateOnly");
        Assert.Contains(DataRecognition.Suggest(graph, "evidence:editor").Groups.Single(g => g.Path == target).Uncertainty,
            u => u.Contains("incomplete", StringComparison.OrdinalIgnoreCase));
        var changed = index with { Entries = index.Entries.Select(e => e.Path == exe ? e with { SizeBytes = 2 } : e).ToArray() };
        var copy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe", new string('A', 64),
            "Editor", null, null, [], false, false);
        var changedGraph = ModuleRegistry.CreateBundled().BuildEntities(changed, catalog: new([], [copy]), evidence: evidence);
        Assert.DoesNotContain(changedGraph.Links, l => l.From == $"copy:{copy.Id:N}" && l.Evidence.Source == "ExecutablePathAndMetadata");
        Assert.Equal("IdentityChanged", DataRecognition.Suggest(changedGraph, "evidence:editor").InstallationBinding);
    }

    [Fact]
    public void MissingCatalogFolderAndEvidenceShareOneResource()
    {
        const string exe = @"Q:\Apps\Editor\editor.exe";
        const string folder = @"R:\Offline\Saves";
        var index = new PathIndexDocument(1, [@"Q:\Apps"], [new(exe, false, Time, Time, false, 1)], [], Time);
        var copy = new CatalogEntry(Guid.NewGuid(), Path.GetDirectoryName(exe)!, "editor.exe",
            new string('A', 64), "Editor", null, null, [], false, false) { Folders = [new(folder, "Save")] };
        var evidence = new ProductDataEvidence([new("editor", "editor", exe, 1, Time)],
            [new(folder, "editor", "Usage", "ProfileReference", Time, folder, "Observed")]);
        var graph = ModuleRegistry.CreateBundled().BuildEntities(index, catalog: new([], [copy]), evidence: evidence);
        Assert.Single(graph.Nodes.Values, n => n.Resource?.Location == folder);
        var group = Assert.Single(DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups, g => g.Path == folder);
        Assert.Equal(ObservationState.Unobserved, group.State);
        Assert.Contains(group.Sources, s => s.Source == "Catalog");
        Assert.Contains(group.Sources, s => s.Source == "ProfileReference");
    }
}

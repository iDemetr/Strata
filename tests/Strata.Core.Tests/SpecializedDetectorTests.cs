using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class SpecializedDetectorTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string Root = @"Q:\Fiction";
    private static PathIndexDocument Snapshot(params string[] files) =>
        new(1, [Root], files.Select(p => new IndexEntry(Root + @"\" + p, false, Time, Time, false, 12)).ToArray(), [], Time);

    [Fact]
    public void ProgressRequiresContextAndKeepsCacheAndStaleEvidence()
    {
        var index = Snapshot(@"Game\Saves\slot01", @"Game\Saves\slot02",
            @"Game\Cache\slot03.sav", @"Project\tests\fixtures\slot04.sav",
            @"Game\Settings\settings.json", @"Game\Cloud\sync.marker",
            @"Game\Templates\slot05.sav", @"Game\Cache\random.dat", @"Documents\report.sav");
        index = index with { Entries = index.Entries.Select(e => e.Path.EndsWith("slot02") ? e with { Stale = true } : e).ToArray() };
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index);
        var progress = graph.Nodes.Values.Where(n => n.TypeId == "GameProgress").ToArray();
        Assert.Contains(progress, p => p.Facts.Any(f => f.Property == "Role" && f.Value == "GameProgress"));
        var files = PathIndex.DiscoverDataFiles(index, modules, limit: 100).Files;
        Assert.Contains(files, f => f.Path.EndsWith(@"Cache\slot03.sav") && f.Roles.Contains("GameProgress"));
        Assert.Contains(files, f => f.Path.EndsWith(@"Saves\slot02") && f.State == ObservationState.Stale);
        Assert.DoesNotContain(files, f => f.Roles.Contains("GameProgress") &&
            (f.Path.Contains(@"fixtures\") || f.Path.Contains(@"Templates\") || f.Path.EndsWith("report.sav") || f.Path.EndsWith("random.dat")));
        Assert.True(modules.SetEnabled("game-progress", false));
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "GameProgress");
        Assert.DoesNotContain(PathIndex.DiscoverDataFiles(index, modules, limit: 100).Files, f => f.Roles.Contains("GameProgress"));
    }

    [Fact]
    public void AddOnsAreIndependentCandidatesAndNeverImplicitSelections()
    {
        var index = Snapshot(@"Game\Mods\Weather\manifest.json", @"Game\Mods\Weather\weather.pak",
            @"Game\Mods\Weather\README.md", @"Game\Mods\Other\readme.txt",
            @"Editor\Plugins\Tools\plugin.json", @"Editor\Plugins\Tools\tools.dll",
            @"Browser\Extensions\abc\manifest.json", @"Browser\Extensions\abc\main.js",
            @"Documents\Mods\Notes\readme.md");
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index);
        var addon = Assert.Single(graph.Nodes.Values, n => n.TypeId == "Mod");
        Assert.Contains(addon.Facts, f => f.Property == "AddOnName" && f.Value == "Weather");
        Assert.Single(graph.Nodes.Values, n => n.TypeId == "Plugin");
        Assert.Single(graph.Nodes.Values, n => n.TypeId == "Extension");
        var resources = graph.Select(addon.Id);
        Assert.Contains(resources.Items, r => r.Resource!.Location.EndsWith("weather.pak"));
        Assert.All(resources.Items, r => Assert.True(r.Protected));
        var selected = PathIndex.DiscoverDataFiles(index, modules, picks: [Root + @"\Game\Mods\Weather\weather.pak"]);
        Assert.EndsWith("weather.pak", Assert.Single(selected.Selection!.Items).Resource!.Location);
        var docs = Assert.Single(selected.Files, f => f.Path.EndsWith(@"Weather\README.md"));
        Assert.DoesNotContain(docs.Assessments, a => a.Recommendation == "Review for backup");
        Assert.True(modules.SetEnabled("game-mods", false));
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "Mod");
        Assert.Contains(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "Plugin");
        Assert.True(modules.SetEnabled("app-plugins", false));
        Assert.True(modules.SetEnabled("browser-extensions", false));
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId is "Mod" or "Plugin" or "Extension");
    }
}

public sealed class SpecializedAssociationTests
{
    [Fact]
    public void CompetingHostsAndPrivateFilesRemainReviewable()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string package = root + @"\Mods\Fog";
        const string payload = package + @"\fog.pak";
        const string privateFile = package + @"\Documents\notes.txt";
        const string instructions = package + @"\INSTALL.txt";
        const string a = root + @"\a.exe";
        const string b = root + @"\b.exe";
        var entries = new[] { a, b, payload, privateFile, instructions, package + @"\manifest.json" }
            .Select(p => new IndexEntry(p, false, time, time, false, 1)).ToArray();
        var index = new PathIndexDocument(1, [root], entries, [], time);
        var evidence = new ProductDataEvidence([new("a", "A", a, 1, time), new("b", "B", b, 1, time)], [], []);
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index, evidence: evidence);
        var mod = Assert.Single(graph.Nodes.Values, n => n.TypeId == "Mod");
        Assert.Equal(2, graph.Links.Count(l => l.Kind == Relation.Usage && l.To == mod.Id));
        var resource = Assert.Single(graph.Nodes.Values, n => n.Resource?.Location == privateFile);
        Assert.True(resource.Safeguards.HasFlag(Protection.Personal));
        var files = PathIndex.DiscoverDataFiles(index, modules, evidence: evidence).Files;
        Assert.DoesNotContain(Assert.Single(files, f => f.Path == instructions).Assessments,
            a => a.Recommendation == "Review for backup");
        Assert.Contains(Assert.Single(files, f => f.Path == privateFile).Assessments,
            a => a.Recommendation == "Review for backup");
    }
}

public sealed class SpecializedNearMissTests
{
    [Fact]
    public void PackageDocumentationAndFixturesDoNotEstablishProgressOrBackupValue()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Documents";
        var paths = new[] {
            @"Q:\Documents\Mods\Fog\INSTALL.txt",
            @"Q:\Documents\Mods\Fog\settings\user.ini",
            @"Q:\Documents\Mods\Fog\payload.pak",
            @"Q:\Documents\Game\Cloud\slot01.marker",
            @"Q:\Documents\Project\fixtures\slot01.sav",
            @"Q:\Documents\Game\Templates\slot01.sav",
            @"Q:\Documents\Game\Saves\0001",
            @"Q:\Documents\Game\Saves\0002",
            @"Q:\Documents\Game\Cache\slot03.sav"
        };
        var index = new PathIndexDocument(1, [root], paths.Select(p => new IndexEntry(p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        Assert.DoesNotContain(Assert.Single(files, f => f.Path == paths[0]).Assessments,
            a => a.Recommendation == "Review for backup");
        Assert.Contains(Assert.Single(files, f => f.Path == paths[1]).Assessments,
            a => a.Recommendation == "Review for backup");
        Assert.DoesNotContain(files, f => f.Roles.Contains("GameProgress") &&
            (f.Path == paths[3] || f.Path == paths[4] || f.Path == paths[5]));
        foreach (var path in paths.Skip(6))
            Assert.Contains("GameProgress", Assert.Single(files, f => f.Path == path).Roles);
    }
}

public sealed class SpecializedStructureTests
{
    [Fact]
    public void OpaqueSlotsAndRemoteSavesExcludeGeneratedAndUnrelatedPackages()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] {
            @"Game\save03\world\chunk.bin", @"Game\save03\player\state",
            @"Game\save03\settings\user.ini", @"Game\save03\.cache\generated.bin",
            @"userdata\123\456\remote\slot01.sav", @"userdata\123\456\remote\art.png",
            @"Game\Mods\Wrong\wrong.xpi", @"Browser\Extensions\Wrong\wrong.dll",
            @"Documents\Mods\Fog\manifest.json", @"Documents\Mods\Fog\payload.opaque",
            @"Documents\Mods\Fog\settings\user.ini"
        };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path.EndsWith("chunk.bin")).Roles);
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path.EndsWith("state")).Roles);
        Assert.DoesNotContain(files, f => f.Roles.Contains("GameProgress") &&
            (f.Path.EndsWith("art.png") || f.Path.EndsWith("generated.bin") || f.Path.EndsWith("user.ini")));
        var graph = modules.BuildEntities(index);
        Assert.DoesNotContain(graph.Nodes.Values, n => n.TypeId == "Extension");
        var mod = Assert.Single(graph.Nodes.Values, n => n.TypeId == "Mod" && n.Label == "Fog");
        Assert.Contains(graph.Select(mod.Id).Items, n => n.Resource!.Location.EndsWith("payload.opaque"));
        Assert.DoesNotContain(Assert.Single(files, f => f.Path.EndsWith("payload.opaque")).Assessments,
            a => a.Recommendation == "Review for backup");
    }
}

public sealed class SpecializedRemoteTests
{
    [Fact]
    public void RemoteNumberedMembersRequireProgressEvidence()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { @"userdata\123\456\remote\0001", @"userdata\123\456\remote\0002",
            @"userdata\123\456\remote\art.png", @"userdata\123\456\remote\sync_autocloud.vdf",
            @"userdata\123\789\remote\0001", @"Game\Saves\1234\art.png" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled()).Files;
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path.EndsWith(paths[0])).Roles);
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path.EndsWith(paths[1])).Roles);
        Assert.DoesNotContain(files, f => f.Roles.Contains("GameProgress") &&
            paths.Skip(2).Any(p => f.Path.EndsWith(p)));
    }
}

public sealed class SpecializedStalenessTests
{
    [Fact]
    public void StalePayloadIsDisclosedForFreshNeighborInBothViews()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string manifest = root + @"\Mods\Fog\manifest.json";
        const string payload = root + @"\Mods\Fog\fog.pak";
        var index = new PathIndexDocument(1, [root], [
            new(manifest, false, time, time, false, 1),
            new(payload, false, time, time, true, 1)], [], time);
        var modules = ModuleRegistry.CreateBundled();
        var graph = modules.BuildEntities(index);
        var mod = Assert.Single(graph.Nodes.Values, n => n.TypeId == "Mod");
        Assert.Contains("stale", mod.Origin.Reason, StringComparison.OrdinalIgnoreCase);
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        Assert.Contains(Assert.Single(files, f => f.Path == manifest).Sources,
            s => s.Contains("stale", StringComparison.OrdinalIgnoreCase));
        modules.SetEnabled("game-mods", false);
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "Mod");
        Assert.DoesNotContain(PathIndex.DiscoverDataFiles(index, modules).Files,
            f => f.Roles.Contains("Modification"));
    }
}

public sealed class SpecializedProgressExclusionTests
{
    [Fact]
    public void NumberedSaveSettingsRemainReviewableWithoutProgressDetector()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string settings = root + @"\Game\Save01\mod_settings.bin";
        const string preferences = root + @"\Game\Checkpoint2\user_preferences.bin";
        const string payload = root + @"\Game\Save01\world.bin";
        const string unrelated = root + @"\Game\Other\mod_settings.bin";
        var index = new PathIndexDocument(1, [root], new[] { settings, preferences, payload, unrelated }
            .Select(p => new IndexEntry(p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        foreach (var enabled in new[] { true, false })
        {
            modules.SetEnabled("game-progress", enabled);
            var files = PathIndex.DiscoverDataFiles(index, modules).Files;
            var graph = modules.BuildEntities(index);
            foreach (var path in new[] { settings, preferences })
            {
                var file = Assert.Single(files, f => f.Path == path);
                Assert.Contains("Settings", file.Roles);
                Assert.DoesNotContain("GameProgress", file.Roles);
                Assert.Contains(file.Assessments, a => a.Recommendation == "Review for backup");
                var resource = Assert.Single(graph.Nodes.Values, n => n.Resource?.Location == path);
                Assert.Contains(resource.Facts, f => f.Property == "Role" && f.Value == "Settings");
                Assert.DoesNotContain(resource.Facts, f => f.Property == "Role" && f.Value == "GameProgress");
            }
            foreach (var path in new[] { payload, unrelated })
                Assert.DoesNotContain(files.Where(f => f.Path == path), f => f.Roles.Contains("Settings"));
        }
    }

    [Fact]
    public void NamedSaveTreesKeepOpaqueMembersButExcludeUnrelatedFiles()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { @"Game\Save1\world.map", @"Game\Save1\player.autosave_player",
            @"Game\Save1\region.png_petri", @"Game\Save1\data.CRAB", @"Game\Save1\mod_settings.bin",
            @"Game\Save1\driver.dll", @"Game\Save1\image.png" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        var graph = modules.BuildEntities(index);
        var members = graph.Nodes.Values.Where(n => n.TypeId == "GameProgress")
            .SelectMany(n => graph.Select(n.Id).Items).Select(n => n.Resource!.Location).ToHashSet();
        foreach (var path in paths.Take(4))
        {
            Assert.Contains("GameProgress", Assert.Single(files, f => f.Path == root + @"\" + path).Roles);
            Assert.Contains(root + @"\" + path, members);
        }
        foreach (var path in paths.Skip(4))
        {
            Assert.DoesNotContain(files, f => f.Path == root + @"\" + path && f.Roles.Contains("GameProgress"));
            Assert.DoesNotContain(root + @"\" + path, members);
        }
    }

    [Fact]
    public void StaleEmptyAndFixtureFilesDoNotCorroborateGenericSlots()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var entries = new IndexEntry[] {
            new(root + @"\Game\Slot1\world.map", false, time, time, false, 1),
            new(root + @"\Game\Slot1\old.sdd", false, time, time, true, 1),
            new(root + @"\Game\Slot1\empty.bin", false, time, time, false, 0),
            new(root + @"\Game\Slot1\fixtures\sample.bin", false, time, time, false, 1) };
        var index = new PathIndexDocument(1, [root], entries, [], time);
        var modules = ModuleRegistry.CreateBundled();
        Assert.DoesNotContain(modules.BuildEntities(index).Nodes.Values, n => n.TypeId == "GameProgress");
        Assert.DoesNotContain(PathIndex.DiscoverDataFiles(index, modules).Files, f => f.Roles.Contains("GameProgress"));
    }

    [Fact]
    public void NumberedFoldersDoNotEstablishProgressInFilesOrGraph()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { @"Game\cache\Slot2\image.png", @"Hardware\Slot1\driver.dll",
            @"Other\123\data.bin", @"UserCreations\slot01.sav",
            @"Game\cache\slot03.sav", @"Game\Saves\slot_0.1.hws",
            @"Game\Saves\Slot4\world.bin", @"Game\Saves\Slot4\player\state",
            @"Game\Saves\1234\art.png", @"Game\save03\image.png" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        var graph = modules.BuildEntities(index);
        var progressMembers = graph.Nodes.Values.Where(n => n.TypeId == "GameProgress")
            .SelectMany(n => graph.Select(n.Id).Items).Where(n => n.Resource != null)
            .Select(n => n.Resource!.Location).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Take(4).Concat(paths.Skip(8)))
        {
            Assert.DoesNotContain(files, f => f.Path == root + @"\" + path && f.Roles.Contains("GameProgress"));
            Assert.DoesNotContain(root + @"\" + path, progressMembers);
        }
        foreach (var path in paths.Skip(4).Take(4))
        {
            Assert.Contains("GameProgress", Assert.Single(files, f => f.Path == root + @"\" + path).Roles);
            Assert.Contains(root + @"\" + path, progressMembers);
        }
    }

    [Fact]
    public void CorroboratedSlotsAndExplicitSaveFormatsRemainRecognized()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { @"Game\Slot1\world.bin", @"Game\Slot1\player\state",
            @"Hardware\Slot1\driver.dll", @"Mods\Example\slot01.sav",
            @"userdata\123\456\remote\slot01.sav", @"Game\savegames\1.save" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled()).Files;
        foreach (var path in paths.Where(p => !p.EndsWith("driver.dll")))
            Assert.Contains("GameProgress", Assert.Single(files, f => f.Path == root + @"\" + path).Roles);
        Assert.DoesNotContain(files, f => f.Path.EndsWith("driver.dll") && f.Roles.Contains("GameProgress"));
    }

    [Fact]
    public void TemplateAndCacheSuffixesNeverBecomeProgress()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { @"Game\Saves\template01.sav", @"Game\Saves\tutorial.sav",
            @"Game\save03\chunk.cache", @"Game\save03\.cache\chunk.bin", @"Game\save03\world.bin" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(root + @"\" + p, false, time, time, false, 1)).ToArray(), [], time);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled()).Files;
        Assert.DoesNotContain(files, f => f.Roles.Contains("GameProgress") &&
            paths.Take(4).Any(p => f.Path.EndsWith(p)));
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path.EndsWith(paths[4])).Roles);
    }
}

public sealed class SpecializedValueSeparationTests
{
    [Fact]
    public void SaveSamplesDoNotHideUnrelatedPersonalNotes()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Documents";
        var paths = new[] { root + @"\CustomTemplates\alpha_template.sav",
            root + @"\CustomTemplates\Template01.sav", root + @"\CustomTemplates\notes.txt",
            root + @"\Game\save03\empty", root + @"\Game\save03\world.bin" };
        var index = new PathIndexDocument(1, [root], paths.Select((p, i) =>
            new IndexEntry(p, false, time, time, false, i == 3 ? 0 : 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        foreach (var path in paths.Take(2))
            Assert.DoesNotContain(Assert.Single(files, f => f.Path == path).Assessments,
                a => a.Recommendation == "Review for backup");
        Assert.Contains(Assert.Single(files, f => f.Path == paths[2]).Assessments,
            a => a.Recommendation == "Review for backup");
        Assert.DoesNotContain(files, f => f.Path == paths[3] && f.Roles.Contains("GameProgress"));
        Assert.Contains("GameProgress", Assert.Single(files, f => f.Path == paths[4]).Roles);
        var groups = PathIndex.DiscoverData(index, modules).Groups;
        Assert.DoesNotContain(groups.Where(g => g.Path.EndsWith("CustomTemplates") && g.Role == "Save")
            .SelectMany(g => g.Assessments), a => a.Recommendation == "Review for backup");
    }

    [Fact]
    public void WeakModificationHintsDoNotEstablishValue()
    {
        var modules = ModuleRegistry.CreateBundled();
        foreach (var enabled in new[] { true, false })
        {
            modules.SetEnabled("game-mods", enabled);
            var assessments = modules.AssessData(@"Q:\Documents\Mods\Fog\payload.bin", "File",
                ["Personal", "Modification"], ObservationState.Fresh);
            Assert.DoesNotContain(assessments, a => a.Recommendation == "Review for backup");
            var personal = modules.AssessData(@"Q:\Documents\Mods\Fog\Documents\notes.txt", "File",
                ["Personal", "Modification"], ObservationState.Fresh);
            Assert.Contains(personal, a => a.Recommendation == "Review for backup");
            var settings = modules.AssessData(@"Q:\Documents\Mods\Fog\settings\user.ini", "File",
                ["Personal", "Settings"], ObservationState.Fresh);
            Assert.Contains(settings, a => a.Recommendation == "Review for backup");
        }
    }
}

public sealed class SpecializedDisabledValueTests
{
    [Fact]
    public void PackageContextAndPrivateSettingsRemainSeparateWhenDisabled()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Documents";
        const string payload = root + @"\Mods\Fog\payload.opaque";
        const string settings = root + @"\Mods\Fog\settings\user.ini";
        const string notes = root + @"\Mods\Fog\Documents\notes.txt";
        var paths = new[] { payload, settings, notes, root + @"\Mods\Fog\README.txt", root + @"\Mods\Fog\manifest.json" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(p, false, time, time, false, 1)).ToArray(), [], time);
        var modules = ModuleRegistry.CreateBundled();
        foreach (var enabled in new[] { true, false })
        {
            modules.SetEnabled("game-mods", enabled);
            var files = PathIndex.DiscoverDataFiles(index, modules).Files;
            Assert.DoesNotContain(Assert.Single(files, f => f.Path == payload).Assessments,
                a => a.Recommendation == "Review for backup");
            Assert.Contains(Assert.Single(files, f => f.Path == settings).Assessments,
                a => a.Recommendation == "Review for backup");
            Assert.Contains(Assert.Single(files, f => f.Path == notes).Assessments,
                a => a.Recommendation == "Review for backup");
            Assert.DoesNotContain(PathIndex.DiscoverData(index, modules).Groups.Where(g => g.Path == Path.GetDirectoryName(payload))
                .SelectMany(g => g.Assessments), a => a.Recommendation == "Review for backup");
        }
    }
}

public sealed class SpecializedTutorialValueTests
{
    [Fact]
    public void TutorialNamedProgressRemainsReviewableWhileSuppliedTemplatesDoNot()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        var paths = new[] { root + @"\Saves\tutorial_scores.sav", root + @"\Saves\my_tutorial.sav",
            root + @"\Saves\slot_template.sav", root + @"\Tutorials\slot01.sav" };
        var index = new PathIndexDocument(1, [root], paths.Select(p =>
            new IndexEntry(p, false, time, time, false, 1)).ToArray(), [], time);
        var files = PathIndex.DiscoverDataFiles(index, ModuleRegistry.CreateBundled()).Files;
        foreach (var path in paths.Take(2))
        {
            var file = Assert.Single(files, f => f.Path == path);
            Assert.Contains(file.Assessments, a => a.Recommendation == "Review for backup");
            Assert.DoesNotContain("GameProgress", file.Roles);
        }
        foreach (var path in paths.Skip(2))
            Assert.DoesNotContain(Assert.Single(files, f => f.Path == path).Assessments,
                a => a.Recommendation == "Review for backup");
    }
}

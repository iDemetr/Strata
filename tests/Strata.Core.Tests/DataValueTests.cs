using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DataValueTests
{
    [Fact]
    public void ConflictingPackageHintsPreserveExplicitPersonalData()
    {
        var modules = ModuleRegistry.CreateBundled();
        foreach (var role in new[] { "Save", "GameProgress", "Settings" })
        {
            var assessments = modules.AssessData(@"Q:\Game\Mods\Example\data.pak", "File",
                ["PackageContent", role], ObservationState.Fresh);
            Assert.Contains(assessments, a => a.Value == "PotentialUserValue" && a.Recommendation == "Review for backup");
            Assert.Contains(assessments, a => a.Value == "Operational");
        }
        var save = modules.AssessData(@"Q:\Game\Mods\Example\slot01.sav", "File",
            ["PackageContent", "Save"], ObservationState.Fresh);
        Assert.Contains(save, a => a.Recommendation == "Review for backup");
    }

    [Fact]
    public void ModSettingsRemainReviewableWithoutPackageEvidence()
    {
        var modules = ModuleRegistry.CreateBundled();
        var settings = modules.AssessData(@"Q:\Engine\Mods\example-name.ini", "File",
            ["Personal", "Modification"], ObservationState.Fresh);
        Assert.Contains(settings, a => a.Value == "PotentialUserValue");
        foreach (var (path, roles) in new (string, string[])[]
        {
            (@"Q:\Engine\Mods\Example\README.txt", ["Personal", "ModificationDocumentation"]),
            (@"Q:\Engine\Mods\Example\default.ini", ["Personal", "PackageContent"]),
            (@"Q:\Engine\Mods\Example\custom.ini", ["Personal", "Modification"]),
            (@"Q:\Engine\tests\slot01.sav", ["Save", "PackageContent"]),
            (@"Q:\Engine\templates\slot01_template.sav", ["Save", "PackageContent"]),
            (@"Q:\Engine\_autocloud.marker", ["Save", "PackageContent"])
        })
            Assert.DoesNotContain(modules.AssessData(path, "File", roles, ObservationState.Fresh),
                a => a.Value == "PotentialUserValue");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IndexedSaveAndModSettingsRemainReviewable(bool modsEnabled)
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Engine";
        const string exe = root + @"\game.exe";
        const string save = root + @"\Mods\Example\slot01.sav";
        const string payload = root + @"\Mods\Example\data.pak";
        const string settings = root + @"\Mods\example-name.ini";
        var index = new PathIndexDocument(1, [root],
            [new(root, true, null, time, false), new(exe, false, time, time, false, 1),
             new(save, false, time, time, false, 1), new(payload, false, time, time, false, 1),
             new(settings, false, time, time, false, 1)], [], time);
        var copy = new CatalogEntry(Guid.NewGuid(), root, "game.exe", new string('A', 64),
            "Fiction", null, null, [], false, false);
        var modules = ModuleRegistry.CreateBundled();
        Assert.True(modules.SetEnabled("game-mods", modsEnabled));
        var files = PathIndex.DiscoverDataFiles(index, modules).Files;
        foreach (var path in new[] { save, settings })
            Assert.Contains(Assert.Single(files, f => f.Path == path).Assessments,
                a => a.Value == "PotentialUserValue" && a.Recommendation == "Review for backup");
        Assert.DoesNotContain(Assert.Single(files, f => f.Path == payload).Assessments,
            a => a.Value == "PotentialUserValue");
        var graph = modules.BuildEntities(index, catalog: new([], [copy]));
        var groups = DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups;
        foreach (var path in new[] { save, settings })
            Assert.Equal("Review for backup", Assert.Single(groups, g => g.Path == path).Recommendation);
    }

    private sealed class FictionalAssessor : IDataValueAssessor
    {
        public string Id => "fictional-value";
        public DataValueAssessment[] Assess(string path, string kind, string[] roles, ObservationState state) =>
            [new("ignored", "PotentialUserValue", "Unknown", "Review for backup", "Fixture evidence", "Unverified")];
    }

    [Fact]
    public void ValueAndReproducibilityRemainSeparateAndConflictingHintsSurvive()
    {
        var modules = ModuleRegistry.CreateBundled();
        var save = modules.AssessData(@"Q:\Game\Cache\slot.sav", "File", ["Save", "CacheOrTemporaryContext"], ObservationState.Fresh);
        Assert.Contains(save, a => a.Value == "PotentialUserValue" && a.Reproducibility == "Unknown");
        Assert.Contains(save, a => a.Reproducibility == "PossiblyReproducible");
        var git = modules.AssessData(@"Q:\Work\Repo\.git\objects\a", "File", ["ProjectContent"], ObservationState.Fresh);
        Assert.Contains(git, a => a.Value == "PotentialProjectHistory");
        var dependency = modules.AssessData(@"Q:\Work\Repo\node_modules\lib\x.js", "File", ["ProjectContent"], ObservationState.Fresh);
        Assert.Contains(dependency, a => a.Reproducibility == "PossiblyReproducible");
        var unknown = modules.AssessData(@"Q:\Unknown\x", "File", [], ObservationState.Unobserved);
        Assert.Contains(unknown, a => a.Recommendation == "Review after refreshing observations");
    }

    [Fact]
    public void DisabledAndAdditionalAssessorsUseTheSameGraphContract()
    {
        var time = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string exe = root + @"\game.exe";
        const string save = root + @"\slot.sav";
        var index = new PathIndexDocument(1, [root],
            [new(root, true, null, time, false), new(exe, false, time, time, false, 1),
             new(save, false, time, time, false, 5)], [], time);
        var copy = new CatalogEntry(Guid.NewGuid(), root, "game.exe", new string('A', 64),
            "Fiction", null, null, [], false, false);
        var modules = ModuleRegistry.CreateBundled();
        Assert.True(modules.SetEnabled(ModuleRegistry.DataValueModule, false));
        Assert.Equal("Review manually", Assert.Single(modules.AssessData(save, "File", ["Save"], ObservationState.Fresh)).Recommendation);
        var before = modules.BuildEntities(index, catalog: new([], [copy]));
        modules.RegisterDataValue(new FictionalAssessor());
        var after = modules.BuildEntities(index, catalog: new([], [copy]));
        DataSuggestion Suggest(EntityGraph graph) => Assert.Single(DataRecognition.Suggest(graph, $"copy:{copy.Id:N}").Groups, g => g.Path == save);
        Assert.Equal("Review manually", Suggest(before).Recommendation);
        Assert.Equal("Review for backup", Suggest(after).Recommendation);
        Assert.Equal("fictional-value", Assert.Single(Suggest(after).Assessments).Source);
    }
}

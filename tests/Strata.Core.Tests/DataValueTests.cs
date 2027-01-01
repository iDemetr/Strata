using CORE.Entities;
using CORE.Indexing;
using CORE.Library;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class DataValueTests
{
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

using CORE.ConfigsAndPolicy.Detectors;
using CORE.Logic.Detectors;
using CORE.Logic.Detectors.Interfaces;
using CORE.Logic.Detectors.Rules;
using Xunit;

namespace Strata.Core.Tests;

public class DetectionTests
{
    private static readonly DirectoryEvidence Folder =
        new(@"C:\Fixture\Editor", @"C:\Fixture", ["settings.json"]);

    [Fact]
    public void NoRulesLeavesFolderUnknown()
    {
        var decision = new DetectionEngine().Explain(Folder, ExecutionPhase.Deep);
        Assert.Equal(DetectionOutcome.NoMatch, decision.Outcome);
        Assert.Empty(decision.Candidates);
        Assert.Null(decision.Match);
    }

    [Fact]
    public void ConflictingDetectorsPreserveBothExplanations()
    {
        var engine = new DetectionEngine();
        engine.Register(new EntityRules("settings", TypeDetection.Config, 10, new RequireAnyRegex("settings")));
        engine.Register(new EntityRules("json", TypeDetection.Data, 10, new RequireAnyRegex("json")));
        var decision = engine.Explain(Folder, ExecutionPhase.Deep);
        Assert.Equal(DetectionOutcome.Ambiguous, decision.Outcome);
        Assert.Equal(2, decision.Candidates.Count);
        Assert.Contains(decision.Candidates, c => c.DetectorID == "settings");
        Assert.Contains(decision.Candidates, c => c.DetectorID == "json");
        Assert.Null(engine.Evaluate(Folder, ExecutionPhase.Deep));
    }

    [Theory]
    [InlineData(9, 1.0, true)]
    [InlineData(10, 0.75, true)]
    [InlineData(10, 0.89, false)]
    public void PriorityThenScoreDetermineMatch(int priority, double score, bool matched)
    {
        var first = Candidate("specific", 10, 0.9);
        var other = Candidate("generic", priority, score);
        var decision = ConflictResolver.Resolve([other, first]);
        Assert.Same(first, decision.Candidates[0]);
        Assert.Same(matched ? first : null, decision.Match);
    }

    [Fact]
    public void OneOfTwoOptionalSignalsContributesHalf()
    {
        var rule = new OptionalRegex("settings", "preferences");
        Assert.Equal(0.5, rule.Evaluate(new RuleContext { Evidence = Folder, Phase = ExecutionPhase.Shallow }));
    }

    [Theory]
    [InlineData(@"D:\Games\steamapps\common\Orbit", true)]
    [InlineData(@"D:\Games\SteamApps\Common\Orbit\", true)]
    [InlineData(@"D:\Games\steamapps\common", false)]
    [InlineData(@"D:\Games\steamapps\common\Orbit\bin", false)]
    [InlineData(@"D:\Games\notsteamapps\common\Orbit", false)]
    public void SteamRuleMatchesOnlyDirectGameFolders(string path, bool expected)
    {
        var evidence = new DirectoryEvidence(path, @"D:\Games", []);
        var result = DetectionRules.DetectorSteamGame.Evaluate(
            new RuleContext { Evidence = evidence, Phase = ExecutionPhase.Shallow });
        Assert.Equal(expected, result != null);
    }

    private static DetectionResult Candidate(string name, int priority, double score) =>
        new() { DetectorID = name, Priority = priority, Score = score,
                Type = TypeDetection.Config, Evidence = Folder };
}

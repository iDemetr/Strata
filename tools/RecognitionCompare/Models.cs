using System.Text.Json;

internal sealed record Root(string Path, string Origin);
internal sealed record Component(string Path, string Kind, string[] Evidence);
internal sealed record ExecutableHypothesis(string Path, string Role, string Group, string[] Evidence);
internal sealed record Entry(string Path, string Name, string Type, string Status, string? MainExecutable,
    Component[] Components, string[] Evidence, bool Ambiguous, string? Disposition = null,
    string[]? LaunchCandidates = null, string[]? ReleasePaths = null, string? Uncertainty = null,
    ExecutableHypothesis[]? ExecutableHypotheses = null);
internal sealed record Artifact(string Path, string Kind, string[] Evidence);
internal sealed record Issue(string Path, string Reason);
internal sealed record Report(int SchemaVersion, string RunId, bool Complete, string CoreModuleId,
    Root[] Roots, Entry[] Entries, Artifact[] Artifacts, Issue[] Issues, JsonElement Metrics,
    DateTimeOffset? StartedUtc, DateTimeOffset? CompletedUtc);
internal sealed record Assessment(int Rank, string Path, string Priority, string Decision, string Confidence,
    string? ExpectedProductPath, string? RelativeTopology, string[]? Evidence, string? Alternative, string? Uncertainty, string? Reason, JsonElement? SourceEvidence);
internal sealed record AssessmentFile(int SchemaVersion, string RunId, Assessment[] Entries);
internal sealed record ReviewResult(Assessment Assessment, Entry? Before, Entry? After, string Fate,
    string BeforeEvaluation, string AfterEvaluation, int? BeforeDirectExe, int? AfterDirectExe);
internal sealed record EntryChange(string Path, Entry Before, Entry After, string[] Fields);
internal sealed record MainChange(string Path, string PreviousMain, string? CurrentMain, bool? PreviousStillCandidate,
    string BeforeStatus, string AfterStatus, bool BeforeAmbiguous, bool AfterAmbiguous);
internal sealed record ComponentRecord(string ProductPath, Component Component);
internal sealed record Coverage(int Rows, int UniquePaths, Dictionary<string, int> Exclusions,
    Dictionary<string, int> RowsByRoot);

internal sealed record MainReview(int SchemaVersion, string BeforeRun, string AfterRun, JsonElement[] Entries);
internal sealed record ExeReview(int SchemaVersion, string BeforeRun, JsonElement[] Executables);
internal sealed record ExeComparison(int SchemaVersion, string BeforeRun, string AfterRun,
    JsonElement[] Candidates, JsonElement[] Executables, JsonElement[] PriorEntryChanges, string? Caveat);
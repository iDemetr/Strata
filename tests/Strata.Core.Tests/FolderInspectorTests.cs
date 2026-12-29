using System;
using System.IO;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class FolderInspectorTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataTests-");

    [Theory]
    [InlineData("UnknownVendor", "settings.json", "Config", 0.5)]
    [InlineData("Saves", "slot1.SAV", "Saves", 1)]
    [InlineData("Logs", "events.log", "Logs", 1)]
    [InlineData("GPUCache", "data.cache", "Cache", 1)]
    public void ReportsSignalsWithoutProductDictionary(string name, string file, string id, double score)
    {
        var path = root.CreateSubdirectory(name).FullName;
        File.WriteAllText(Path.Combine(path, file), "");
        var report = FolderInspector.Inspect(path + Path.DirectorySeparatorChar);
        Assert.Equal("Matched", report.Outcome);
        var hint = Assert.Single(report.Candidates);
        Assert.Equal(id, hint.Detector);
        Assert.Equal(score, hint.Score);
        Assert.Contains(hint.Reasons, reason => reason.Contains(file));
    }

    [Fact]
    public void ContradictorySignalsRemainVisible()
    {
        var path = root.CreateSubdirectory("Cache").FullName;
        File.WriteAllText(Path.Combine(path, "slot.sav"), "");
        var report = FolderInspector.Inspect(path);
        Assert.Equal("Ambiguous", report.Outcome);
        Assert.Equal(2, report.Candidates.Length);
    }

    [Fact]
    public void IgnoresNestedFilesAndMisleadingSubstrings()
    {
        var path = root.CreateSubdirectory("Catalog").FullName;
        Directory.CreateDirectory(Path.Combine(path, "settings.json"));
        File.WriteAllText(Path.Combine(path, "settings.json", "slot.sav"), "");
        Assert.Equal("NoMatch", FolderInspector.Inspect(path).Outcome);
    }

    [Fact]
    public void MissingFolderIsNotAnUnknownFolder() =>
        Assert.Throws<DirectoryNotFoundException>(() => FolderInspector.Inspect(Path.Combine(root.FullName, "Missing")));

    public void Dispose() => root.Delete(recursive: true);
}

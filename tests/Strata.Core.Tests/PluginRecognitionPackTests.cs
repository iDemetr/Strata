using System;
using System.IO;
using System.Linq;
using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class PluginRecognitionPackTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataPacks-");

    private const string Pack = """
        {"id":"star-voyage","apiVersion":1,"rules":[
          {"id":"profiles","folder":"Profiles","file":"*.svx","role":"Saves","owner":"Star Voyage"}
        ]}
        """;

    [Fact]
    public void PackAddsEvidenceWithoutChangingObservedResults()
    {
        var folder = root.CreateSubdirectory("Profiles").FullName;
        var file = Path.Combine(folder, "one.svx");
        File.WriteAllText(file, "keep");
        var modules = ModuleRegistry.CreateBundled();
        var before = FolderInspector.Inspect(folder, modules: modules);
        modules.AddRecognitionPack(Pack);
        var report = FolderInspector.Inspect(folder, modules: modules);
        Assert.Equal(before.Outcome, report.Outcome);
        Assert.Equal(before.Candidates, report.Candidates);
        Assert.Empty(report.Owners);
        var hint = Assert.Single(report.PackHints);
        Assert.Equal("star-voyage", hint.Source);
        Assert.Equal("Saves", hint.Role);
        Assert.Contains("File: one.svx", hint.Evidence);
        Assert.Empty(report.PackConflicts);
        Assert.Equal("keep", File.ReadAllText(file));
        Assert.True(modules.SetEnabled("STAR-VOYAGE", false));
        Assert.Empty(FolderInspector.Inspect(folder, modules: modules).PackHints);
        Assert.True(modules.SetEnabled("star-voyage", true));
        Assert.Single(FolderInspector.Inspect(folder, modules: modules).PackHints);
    }

    [Fact]
    public void ConflictsKeepObservedRolesOwnersAndOtherPacksVisible()
    {
        var app = root.CreateSubdirectory("Actual Game").FullName;
        var folder = root.CreateSubdirectory(@"Actual Game\Cache").FullName;
        File.WriteAllText(Path.Combine(folder, "slot.sav"), "");
        var library = AppLibrary.FromApplicationFolders([app]);
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack("""
            {"id":"one","apiVersion":1,"rules":[
              {"id":"r","folder":"Cache","file":"*.sav","role":"Logs","owner":"Other Game"}
            ]}
            """);
        modules.AddRecognitionPack("""
            {"id":"two","apiVersion":1,"rules":[
              {"id":"r","folder":"Cache","file":"*.sav","role":"Saves","owner":"Actual Game"}
            ]}
            """);
        var baseline = FolderInspector.Inspect(folder, library);
        var report = FolderInspector.Inspect(folder, library, modules);
        Assert.Equal(baseline.Outcome, report.Outcome);
        Assert.Equal("Ambiguous", report.Outcome);
        Assert.Equal(2, report.Candidates.Length);
        Assert.Equal("Actual Game", Assert.Single(report.Owners).Name);
        Assert.Equal(2, report.PackHints.Length);
        Assert.Contains(report.PackConflicts, c => c.Source == "one" && c.Against == "observed:Cache");
        Assert.Contains(report.PackConflicts, c => c.Source == "one" && c.Against == "observed-owner:Actual Game");
        Assert.Contains(report.PackConflicts, c => c.Source == "one" && c.Against == "pack:two/r");
        Assert.DoesNotContain(report.PackConflicts, c => c.Source == "two" && c.Against == "observed:Saves");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"id":"x","apiVersion":2,"rules":[]}""")]
    [InlineData("""{"id":"x","apiVersion":1,"rules":[{"id":"a","folder":"../Cache","file":"*","role":"Cache"}]}""")]
    [InlineData("""{"id":"x","apiVersion":1,"rules":[{"id":"a","folder":"Cache","file":"../*","role":"Cache"}]}""")]
    [InlineData("""{"id":"x","apiVersion":1,"rules":[{"id":"a","folder":"Cache","file":"*","role":"Cache","delete":true}]}""")]
    [InlineData("""{"id":"x","id":"y","apiVersion":1,"rules":[]}""")]
    [InlineData("""{"id":"x","apiVersion":1,"rules":[{"id":"a","folder":"*","file":"*","role":"Cache"}]}""")]
    [InlineData("""{"id":"x","apiVersion":1,"rules":[{"id":"a","folder":"Cache","file":"*","role":"Cache"},{"id":"A","folder":"Cache","file":"*","role":"Cache"}]}""")]
    public void InvalidPacksAreRejectedAtomically(string json)
    {
        var modules = ModuleRegistry.CreateBundled();
        Assert.Throws<InvalidDataException>(() => modules.AddRecognitionPack(json));
        Assert.Equal(3, modules.List().Length);
    }

    [Fact]
    public void DuplicatePackIsRejectedAndUnknownProgramHasNoInferredOwner()
    {
        var folder = root.CreateSubdirectory("Profiles").FullName;
        File.WriteAllText(Path.Combine(folder, "one.svx"), "");
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        Assert.Throws<InvalidDataException>(() => modules.AddRecognitionPack(Pack));
        var report = FolderInspector.Inspect(folder, modules: modules);
        Assert.Equal("NoMatch", report.Outcome);
        Assert.Empty(report.Owners);
        Assert.Single(report.PackHints);
        File.Delete(Path.Combine(folder, "one.svx"));
        Assert.Empty(FolderInspector.Inspect(folder, modules: modules).PackHints);
    }

    public void Dispose() => root.Delete(recursive: true);
}
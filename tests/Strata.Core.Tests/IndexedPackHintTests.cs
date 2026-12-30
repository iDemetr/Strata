using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Configuration;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedPackHintTests
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    private const string Root = @"Q:\Fiction";
    private const string Pack = """
        {"id":"star-voyage","apiVersion":1,"rules":[
          {"id":"profiles","folder":"Profiles","file":"*.svx","role":"Saves","owner":"Star Voyage"}
        ]}
        """;

    // Paths are values in an invented index. They are never opened or enumerated.
    private static PathIndexDocument Index(string folder = "Profiles", string file = "one.svx",
        bool stale = false, bool blocked = false)
    {
        var path = Path.Combine(Root, folder);
        return new(1, [Root], [new(Root, true, null, Epoch, false),
            new(path, true, null, Epoch, false), new(Path.Combine(path, file), false, Epoch, Epoch, stale)],
            blocked ? [new(path, "AccessDenied")] : [], Epoch);
    }

    private static ModuleRegistry Configured()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var doc = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        doc["applicationRules"] = JsonNode.Parse("""
            [{"id":"fictional-app","folder":"Example","file":"*.svx","role":"Application","owner":"Example"}]
            """);
        return ModuleRegistry.CreateBundled(PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString())));
    }

    private static IndexedCardInstance Instance(IndexedCardReport report, string folder) =>
        Assert.Single(report.Cards.SelectMany(c => c.Instances), i => i.Path == Path.Combine(Root, folder));

    private static string ParentPack(string parentFile)
    {
        var doc = JsonNode.Parse(Pack)!;
        doc["rules"]![0]!["parentFile"] = parentFile;
        return doc.ToJsonString();
    }

    private static PluginSettings ParentSettings(string parentFile)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var doc = JsonNode.Parse(File.ReadAllText(path))!;
        doc["applicationRules"] = JsonNode.Parse("""
            [{"id":"fictional-app","folder":"Profiles","file":"*.svx","role":"Application"}]
            """);
        doc["applicationRules"]![0]!["parentFile"] = parentFile;
        return PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString()));
    }

    private static PathIndexDocument ParentIndex(string location)
    {
        var index = Index();
        var parentFile = Path.Combine(Root, "LAUNCHER.CFG");
        return location switch
        {
            "current" => index with { Entries = [.. index.Entries, new(parentFile, false, Epoch, Epoch, false)] },
            "stale" => index with { Entries = [.. index.Entries, new(parentFile, false, Epoch, Epoch, true)] },
            "blocked" => index with { Entries = [.. index.Entries, new(parentFile, false, Epoch, Epoch, false)],
                Issues = [new(Root, "AccessDenied")] },
            "directory" => index with { Entries = [.. index.Entries, new(parentFile, true, null, Epoch, false)] },
            "wrong-level" => index with { Entries = [.. index.Entries,
                new(Path.Combine(Root, "Profiles", "LAUNCHER.CFG"), false, Epoch, Epoch, false)] },
            "no-parent" => index with { Entries = [.. index.Entries.Where(e => e.Path != Root),
                new(parentFile, false, Epoch, Epoch, false)] },
            _ => index
        };
    }

    [Theory]
    [InlineData("current", true)]
    [InlineData("stale", false)]
    [InlineData("blocked", false)]
    [InlineData("directory", false)]
    [InlineData("wrong-level", false)]
    [InlineData("no-parent", false)]
    [InlineData("missing", false)]
    public void ParentFileRequiresCurrentDirectParentObservation(string location, bool matches)
    {
        var index = ParentIndex(location);
        var explicitModules = ModuleRegistry.CreateBundled();
        explicitModules.AddRecognitionPack(ParentPack("Launcher.cfg"));
        var settings = ParentSettings("Launcher.cfg");
        var configuredModules = ModuleRegistry.CreateBundled(settings);
        var cases = new[]
        {
            (Report: explicitModules.BuildIndexedCards(index), Source: "star-voyage/profiles"),
            (Report: configuredModules.BuildIndexedCards(index), Source: "Configured application rule: fictional-app"),
            (Report: IndexedCards.Build(index, settings: settings), Source: "Configured application rule: fictional-app")
        };
        foreach (var (report, source) in cases)
        {
            var evidence = report.Cards.SelectMany(c => c.Instances).SelectMany(i => i.Evidence)
                .Where(e => e.Source == source).ToArray();
            if (matches)
                Assert.Contains(evidence, e => e.Detail.Contains("Parent file: Launcher.cfg", StringComparison.Ordinal));
            else
                Assert.Empty(evidence);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("dir/file.cfg")]
    [InlineData(@"dir\file.cfg")]
    [InlineData("*.cfg")]
    [InlineData("file?.cfg")]
    [InlineData(" file.cfg")]
    [InlineData("file.cfg ")]
    public void ParentFileMustBeAnUnpaddedLiteralName(string parentFile)
    {
        var modules = ModuleRegistry.CreateBundled();
        Assert.Throws<InvalidDataException>(() => modules.AddRecognitionPack(ParentPack(parentFile)));
        Assert.Throws<InvalidDataException>(() => ParentSettings(parentFile));
    }

    [Fact]
    public void ConfiguredRuleReachesIndexedCardsWithoutExecutable()
    {
        var modules = Configured();
        var instance = Instance(modules.BuildIndexedCards(Index("Example")), "Example");
        Assert.Equal("RuleHint", instance.State);
        Assert.Null(instance.MainExecutable);
        Assert.Empty(instance.Executables);
        Assert.Null(instance.CatalogId);
        Assert.Null(instance.PassportId);
        Assert.Contains(instance.Evidence, e => e.Source == "Configured application rule: fictional-app" && !e.Confirmed);
        Assert.DoesNotContain(modules.BuildIndexedCards(Index("Example", "one.txt")).Cards,
            c => c.Instances.Any(i => i.Path == Path.Combine(Root, "Example") && i.State == "RuleHint"));
    }

    [Fact]
    public void ExplicitPackProducesUnresolvedHintWithoutIdentity()
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        var report = modules.BuildIndexedCards(Index());
        var card = Assert.Single(report.Cards, c => c.Instances.Any(i => i.Path == Path.Combine(Root, "Profiles")));
        var instance = Assert.Single(card.Instances);
        Assert.Equal("Unresolved", card.Kind);
        Assert.Equal("RuleHint", instance.State);
        Assert.Null(instance.MainExecutable);
        Assert.Null(instance.CatalogId);
        Assert.Null(instance.PassportId);
        Assert.Empty(instance.Executables);
        Assert.Contains(instance.Evidence, e => e.Source == "star-voyage/profiles" && !e.Confirmed);
    }

    [Fact]
    public void ExplicitPackCannotImpersonateConfiguredApplications()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json");
        var doc = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        doc["applicationRules"] = new JsonArray();
        var modules = ModuleRegistry.CreateBundled(PluginSettings.Parse(Encoding.UTF8.GetBytes(doc.ToJsonString())));
        modules.AddRecognitionPack(Pack.Replace("star-voyage", "configured-applications", StringComparison.Ordinal));
        var card = Assert.Single(modules.BuildIndexedCards(Index()).Cards,
            c => c.Instances.Any(i => i.Path == Path.Combine(Root, "Profiles")));
        Assert.Equal("Unresolved", card.Kind);
        Assert.Null(Assert.Single(card.Instances).MainExecutable);
    }

    [Fact]
    public void NearMissAndDisabledPackDoNotProduceHints()
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        Assert.DoesNotContain(modules.BuildIndexedCards(Index(file: "one.txt")).Cards
            .SelectMany(c => c.Instances).SelectMany(i => i.Evidence), e => e.Source == "star-voyage/profiles");
        Assert.True(modules.SetEnabled("star-voyage", false));
        Assert.DoesNotContain(modules.BuildIndexedCards(Index()).Cards
            .SelectMany(c => c.Instances).SelectMany(i => i.Evidence), e => e.Source == "star-voyage/profiles");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void IncompleteFileObservationCannotProduceFreshHint(bool stale, bool blocked)
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        var index = Index(stale: stale, blocked: blocked);
        Assert.DoesNotContain(modules.BuildIndexedCards(index).Cards.SelectMany(c => c.Instances),
            i => i.State == "RuleHint" && i.Evidence.Any(e => e.Source == "star-voyage/profiles"));
    }

    [Fact]
    public void ConflictingPacksRemainVisibleWithoutDuplicateEvidence()
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        modules.AddRecognitionPack("""
            {"id":"other","apiVersion":1,"rules":[
              {"id":"profiles","folder":"Profiles","file":"*.svx","role":"Logs","owner":"Other"}
            ]}
            """);
        var instance = Instance(modules.BuildIndexedCards(Index()), "Profiles");
        Assert.Null(instance.MainExecutable);
        Assert.Single(instance.Evidence, e => e.Source == "star-voyage/profiles" && !e.Detail.StartsWith("Conflict:"));
        Assert.Single(instance.Evidence, e => e.Source == "other/profiles" && !e.Detail.StartsWith("Conflict:"));
        Assert.Contains(instance.Evidence, e => e.Detail.StartsWith("Conflict:"));
    }

    [Fact]
    public void RecognizedFolderRetainsOneCopyOfPackHint()
    {
        var modules = ModuleRegistry.CreateBundled();
        modules.AddRecognitionPack(Pack);
        var index = Index();
        index = index with { Entries = [.. index.Entries,
            new(Path.Combine(Root, "Profiles", "Profiles.exe"), false, Epoch, Epoch, false)] };
        var instance = Instance(modules.BuildIndexedCards(index), "Profiles");
        Assert.Single(instance.Evidence, e => e.Source == "star-voyage/profiles" && !e.Detail.StartsWith("Conflict:"));
    }
}

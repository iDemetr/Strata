using System.Text;
using System.Text.Json.Nodes;
using CORE.Indexing;
using CORE.Modules;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class StorageRoleSettingsTests
{
    private static byte[] Defaults() => File.ReadAllBytes(
        Path.Combine(AppContext.BaseDirectory, "Plugins", "Configuration", "defaults.json"));

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private const string Additions = """
        {
          "version": 1,
          "storageRoles": {
            "saveFolders": ["CheckpointVault"],
            "personalFolders": ["SketchVault"],
            "personalExtensions": [".folio"],
            "saveExtensions": [".checkpoint"],
            "settingsExtensions": [".prefx"],
            "executableExtensions": [".runx"],
            "resourceExtensions": [".resxpack"],
            "settingsNames": ["TunePanel"],
            "resourceNames": ["TextureBank"],
            "resourceMedia": [".medix"],
            "cacheFolders": ["ScratchBank"],
            "tempFolders": ["TransientBank"],
            "backupExtensions": [".safeold"],
            "tempExtensions": [".transx"],
            "logExtensions": [".journalx"]
          }
        }
        """;

    [Fact]
    public void AdditionsExtendDefaultsWithoutChangingOtherSettings()
    {
        var defaults = Defaults();
        var original = PluginSettings.Parse(defaults).StorageRoles;
        var extended = PluginSettings.ParseWithAdditions(defaults, Utf8(Additions)).StorageRoles;
        Assert.True(original.SaveFolders.IsSubsetOf(extended.SaveFolders));
        Assert.True(original.PersonalFolders.IsSubsetOf(extended.PersonalFolders));
        Assert.True(original.PersonalExtensions.IsSubsetOf(extended.PersonalExtensions));
        Assert.Contains("CheckpointVault", extended.SaveFolders.AsEnumerable());
        Assert.Contains(".folio", extended.PersonalExtensions.AsEnumerable());
        Assert.Contains(".medix", extended.PersonalExtensions.AsEnumerable());
        Assert.Contains(".safeold", extended.PersonalExtensions.AsEnumerable());
        Assert.DoesNotContain("CheckpointVault", original.SaveFolders.AsEnumerable());
        Assert.DoesNotContain(".medix", original.PersonalExtensions.AsEnumerable());
    }

    [Fact]
    public void LocalMapGroupsRotatedLogsButProtectsSavesRegardlessOfTheirFinalSuffix()
    {
        var rules = ModuleRegistry.CreateBundledFromSettings(Defaults(), Utf8(Additions)).StorageRoles;
        const string root = @"Q:\Fiction";
        var now = DateTimeOffset.UnixEpoch;
        IndexEntry FileEntry(string file) => new(Path.Combine(root, file), false, now, now, false, 10);
        var index = new PathIndexDocument(1, [root],
        [
            new(root, true, null, now, false), FileEntry("a.journalx"), FileEntry("a.JOURNALX.2"),
            FileEntry("a.journalx.2025-01-02.3.gz"), FileEntry(@"Cache\slot.checkpoint.tmp"),
            FileEntry("b.checkpoint.journalx"), FileEntry("c.journalx.extra.gz")
        ], [], now);
        var map = StorageMap.Build(index, null, rules);
        Assert.Equal(4, Assert.Single(map.Types, t => t.Extension == ".journalx").Files);
        Assert.Equal(3, map.CandidateFiles);
        Assert.All(map.Candidates, c => Assert.Equal("Log", c.Kind));
        Assert.Null(map.SafeRemovalBytes);
        Assert.Equal("Save", StorageRoles.Explain(index.Entries[4].Path, rules).Role);
        Assert.Equal("Temporary", StorageRoles.Classify(index.Entries[4].Path));
        Assert.Equal(1, StorageMap.Build(index).CandidateFiles);
    }

    [Theory]
    [InlineData(@"Q:\Fiction\cHeCkPoInTvAuLt\slot.dat", "Save")]
    [InlineData(@"Q:\Fiction\slot.CHECKPOINT", "Save")]
    [InlineData(@"Q:\Fiction\run.journalx.2.gz", "Log")]
    [InlineData(@"Q:\Fiction\run.journalx.gz", "Log")]
    [InlineData(@"Q:\Fiction\run.journalx.2beta.gz", "Unknown")]
    [InlineData(@"Q:\Fiction\run.journalx.old", "Unknown")]
    [InlineData(@"Q:\Fiction\SketchVault\entry.transx", "Personal")]
    [InlineData(@"Q:\Fiction\ScratchBank\notes.FOLIO.transx", "Content")]
    [InlineData(@"Q:\Fiction\ScratchBank\notes.safeold", "Content")]
    [InlineData(@"Q:\Fiction\TunePanel\value.prefx", "Settings")]
    [InlineData(@"Q:\Fiction\TextureBank\image.medix", "Resources")]
    [InlineData(@"Q:\Fiction\TextureBank\bundle.resxpack", "Resources")]
    [InlineData(@"Q:\Fiction\program.runx", "Executable")]
    [InlineData(@"Q:\Fiction\TransientBank\entry.bin", "Temporary")]
    [InlineData(@"Q:\Fiction\ScratchBank\entry.bin", "Cache")]
    [InlineData(@"Q:\Fiction\ScratchBankish\entry.bin", "Unknown")]
    [InlineData(@"Q:\Fiction\TunePanelish\value.prefx", "Unknown")]
    public void CustomHintsUseExactComponentsAndExtensions(string path, string role)
    {
        var rules = PluginSettings.ParseWithAdditions(Defaults(), Utf8(Additions)).StorageRoles;
        var result = StorageRoles.Explain(path, rules);
        Assert.Equal(role, result.Role);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Theory]
    [InlineData(@"Q:\Fiction\ScratchBank\slot.checkpoint")]
    [InlineData(@"Q:\Fiction\ScratchBank\notes.folio.transx")]
    [InlineData(@"Q:\Fiction\ScratchBank\image.medix")]
    [InlineData(@"Q:\Fiction\ScratchBank\notes.safeold")]
    [InlineData(@"Q:\Fiction\SketchVault\trace.log")]
    [InlineData(@"Q:\Fiction\CheckpointVault\trace.log")]
    public void ProtectiveHintsPreventMapCandidates(string path)
    {
        var rules = PluginSettings.ParseWithAdditions(Defaults(), Utf8(Additions)).StorageRoles;
        var name = path.Split('\\')[^1];
        Assert.True(StorageRoles.HasPersonalContext(path, false, rules));
        Assert.Null(StorageMap.CandidateKind(path, name, rules));
    }

    [Fact]
    public void DirectoryContextIncludesTheDirectoryItself()
    {
        var rules = PluginSettings.ParseWithAdditions(Defaults(), Utf8(Additions)).StorageRoles;
        Assert.True(StorageRoles.HasPersonalContext(@"Q:\Fiction\SketchVault", true, rules));
        Assert.False(StorageRoles.HasPersonalContext(@"Q:\Fiction\SketchVaultish", true, rules));
        Assert.Equal("CacheOrTemporary", StorageMap.CandidateKind(@"Q:\Fiction\ScratchBank\entry.bin", "entry.bin", rules));
        Assert.Equal("Temporary", StorageMap.CandidateKind(@"Q:\Fiction\entry.transx", "entry.transx", rules));
    }

    [Theory]
    [InlineData("""{"version":1,"storageRoles":{"unknown":["x"]}}""")]
    [InlineData("""{"version":1,"storageRoles":{"saveFolders":null}}""")]
    [InlineData("""{"version":1,"storageRoles":{"saveFolders":["../escape"]}}""")]
    [InlineData("""{"version":1,"storageRoles":{"personalExtensions":["invalid"]}}""")]
    [InlineData("""{"version":1,"storageRoles":{"personalExtensions":[".folio",".FOLIO"]}}""")]
    [InlineData("""{"version":1,"storageRoles":{"cacheFolders":["Cache"],"cacheFolders":["Other"]}}""")]
    public void InvalidAdditionsAreRejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => PluginSettings.ParseWithAdditions(Defaults(), Utf8(json)));
    }

    [Fact]
    public void DefaultsRequireTheStorageRolesSection()
    {
        var defaults = JsonNode.Parse(Defaults())!.AsObject();
        Assert.True(defaults.Remove("storageRoles"));
        Assert.Throws<InvalidDataException>(() => PluginSettings.ParseWithAdditions(
            Utf8(defaults.ToJsonString()), Utf8(Additions)));
    }
}

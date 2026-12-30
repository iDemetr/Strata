using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class StorageRolesTests
{
    [Theory]
    [InlineData(@"R:\Portable\OddGame\Cache\slot.sav", "Save")]
    [InlineData(@"S:\OddGame\Saved Games\slot.dat", "Save")]
    [InlineData(@"Q:\Apps\Editor\Mods\asset.tmp", "Personal")]
    [InlineData(@"Q:\Apps\Editor\Backups\trace.log", "Personal")]
    [InlineData(@"Q:\Apps\Editor\Cache\notes.docx.tmp", "Content")]
    [InlineData(@"Q:\Apps\Editor\Cache\photo.jpg", "Content")]
    [InlineData(@"Q:\Documents\photo.jpg", "Personal")]
    [InlineData(@"Q:\Apps\Editor\Resources\photo.jpg", "Resources")]
    [InlineData(@"Q:\Apps\Editor\Resources\photo.jpg.bak", "Content")]
    [InlineData(@"Q:\Apps\Editor\Resources\bundle.zip.backup", "Content")]
    [InlineData(@"Q:\Apps\Editor\config.ini", "Settings")]
    [InlineData(@"Q:\Documents\Saved Games\slot.dat", "Save")]
    [InlineData(@"Q:\Apps\Editor\settings.ini.tmp", "Settings")]
    [InlineData(@"Q:\Apps\Editor\settings.json", "Settings")]
    [InlineData(@"Q:\Apps\Editor\Resources\bundle.zip", "Resources")]
    [InlineData(@"Q:\Apps\Editor\random.json", "Unknown")]
    [InlineData(@"Q:\Apps\Editor\Cache\random.db", "Unknown")]
    [InlineData(@"Q:\Apps\Editor\random.zip", "Unknown")]
    [InlineData(@"Q:\Apps\Editor\Editor.exe", "Executable")]
    [InlineData(@"Q:\Apps\Editor\assets.zip", "Resources")]
    [InlineData(@"Q:\Apps\Editor\Logs\run.log.1.gz", "Log")]
    [InlineData(@"Q:\Apps\Editor\Cache\entry.bin", "Cache")]
    [InlineData(@"Q:\Apps\Editor\Temp\entry.bin", "Temporary")]
    [InlineData(@"Q:\Apps\Editor\entry.tmp", "Temporary")]
    [InlineData(@"Q:\Apps\Editor\catalog.dat", "Unknown")]
    [InlineData(@"Q:\Apps\Editor\Cachet\catalog.dat", "Unknown")]
    [InlineData(@"Q:\Apps\Editor\Cache\settings.json.tmp", "Settings")]
    [InlineData("", "Unknown")]
    public void ClassifiesWithoutFilesystemAccess(string path, string role)
    {
        Assert.Equal(role, StorageRoles.Classify(path));
        var explanation = StorageRoles.Explain(path);
        Assert.Equal(role, explanation.Role);
        Assert.False(string.IsNullOrWhiteSpace(explanation.Reason));
    }

    [Theory]
    [InlineData(@"Q:\Apps\Editor\Cache\slot.sav")]
    [InlineData(@"Q:\Apps\Editor\Cache\notes.docx.tmp")]
    [InlineData(@"Q:\Apps\Editor\Cache\settings.json.tmp")]
    [InlineData(@"Q:\Apps\Editor\Mods\trace.log")]
    [InlineData(@"Q:\Apps\Editor\Backups\trace.log")]
    [InlineData(@"Q:\Apps\Editor\Cache\archive.zip")]
    [InlineData(@"Q:\Apps\Editor\Cache\program.exe")]
    public void ProtectedContentNeverBecomesMapCandidate(string path)
    {
        Assert.Null(StorageMap.CandidateKind(path, path.Split('\\')[^1]));
    }

    [Theory]
    [InlineData(@"Q:\Apps\Editor\Cache\entry.bin", "CacheOrTemporary")]
    [InlineData(@"Q:\Apps\Editor\Temp\entry.bin", "CacheOrTemporary")]
    [InlineData(@"Q:\Apps\Editor\run.log.1.gz", "Log")]
    [InlineData(@"Q:\Apps\Editor\entry.tmp", "Temporary")]
    [InlineData(@"Q:\Apps\Editor\catalog.dat", null)]
    public void MapRetainsCandidateKinds(string path, string? kind)
    {
        Assert.Equal(kind, StorageMap.CandidateKind(path, path.Split('\\')[^1]));
    }
}

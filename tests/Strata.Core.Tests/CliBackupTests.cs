using System.Text;
using CORE.Backup;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CliBackupTests
{
    [Fact]
    public void RestorePreviewsUnlessExplicitlyApplied()
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("source");
        fixture.Write("source/slot.sav", Encoding.UTF8.GetBytes("fictional save"));
        var source = fixture.PathFor("source");
        var archive = fixture.FileAt("backup.zip");
        var destination = fixture.DirectoryAt("destination");

        Assert.False(BackupCommands.Run(["scan"]));
        Assert.True(BackupCommands.Run(["backup", "create", archive, source]));
        Assert.True(BackupCommands.Run(["backup", "inspect", archive]));
        Assert.True(BackupCommands.Run(["backup", "verify", archive]));
        Assert.True(BackupCommands.Run(["backup", "restore", archive, destination]));
        var preview = BackupArchive.Preview(archive, destination);
        var item = Assert.Single(preview);
        Assert.False(File.Exists(item.Path));
        BackupArchiveTests.RegisterRestorePaths(fixture, destination, [item.Path]);
        Assert.True(BackupCommands.Run(["backup", "restore", archive, destination, "--apply"]));
        Assert.Equal(Encoding.UTF8.GetBytes("fictional save"), File.ReadAllBytes(fixture.PathFor(Path.GetRelativePath(fixture.Root, item.Path))));
    }

    [Theory]
    [InlineData("--skip-existing")]
    [InlineData("--unknown")]
    public void RestoreRejectsOptionsWithoutApply(string option)
    {
        Assert.Throws<ArgumentException>(() => BackupCommands.Run(["backup", "restore", "unused.zip", "unused", option]));
    }

    [Fact]
    public void CreateRequiresSources()
    {
        Assert.Throws<ArgumentException>(() => BackupCommands.Run(["backup", "create", "unused.zip"]));
    }
}

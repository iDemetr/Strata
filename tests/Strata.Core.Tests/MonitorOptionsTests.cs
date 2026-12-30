using Xunit;

namespace Strata.Core.Tests;

public class MonitorOptionsTests
{
    [Theory]
    [InlineData("", false, false)]
    [InlineData("--metadata", true, false)]
    [InlineData("--installers", false, true)]
    [InlineData("--metadata --installers", true, true)]
    [InlineData("--installers --metadata", true, true)]
    public void WatchOptionsAreIndependent(string flags, bool metadata, bool installers)
    {
        string[] args = ["index", "watch", "fixture-index", .. flags.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        var options = MonitorCommands.ParseWatch(args);
        Assert.Equal("fixture-index", options.Index);
        Assert.Equal(metadata, options.Metadata);
        Assert.Equal(installers, options.Installers);
    }

    [Theory]
    [InlineData("--metadata --metadata")]
    [InlineData("--installers --installers")]
    [InlineData("--unknown")]
    [InlineData("extra")]
    public void InvalidOptionsAreRejected(string flags)
    {
        string[] args = ["index", "watch", "fixture-index", .. flags.Split(' ')];
        Assert.Throws<ArgumentException>(() => MonitorCommands.ParseWatch(args));
    }

    [Fact]
    public void MissingIndexIsRejected()
    {
        Assert.Throws<ArgumentException>(() => MonitorCommands.ParseWatch(["index", "watch"]));
        Assert.Throws<ArgumentException>(() => MonitorCommands.ParseWatch(["index", "watch", "--metadata"]));
    }
}

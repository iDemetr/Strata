using System.Collections.Frozen;
using System.Collections.Immutable;
using CORE.Plugins.Configuration;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerPromptTests
{
    private static InstallerCandidateSettings Settings(params string[] names) =>
        new(ImmutableArray<string>.Empty, names.ToFrozenSet(StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void TrackingRequiresInteractiveInputAndConfiguredCandidates()
    {
        Assert.Contains("interactive", InstallerCommands.WatchUnavailableReason(true, Settings("setup"))!);
        Assert.Contains("candidate", InstallerCommands.WatchUnavailableReason(false, Settings())!);
        Assert.Null(InstallerCommands.WatchUnavailableReason(false, Settings("setup")));
        var substring = new InstallerCandidateSettings(["setup"], Array.Empty<string>().ToFrozenSet());
        Assert.Null(InstallerCommands.WatchUnavailableReason(false, substring));
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData("NO", false)]
    public void ResponseRequiresExplicitDecisionAndPromptId(string verb, bool expected)
    {
        var prompt = Guid.NewGuid();
        Assert.True(InstallerCommands.TryParseResponse($" {verb} {prompt} ", out var id, out var accepted));
        Assert.Equal(prompt, id);
        Assert.Equal(expected, accepted);
    }

    [Fact]
    public void CommandsAndIncompleteResponsesCannotAuthorizeTracking()
    {
        foreach (var line in new string?[] { null, "", "index watch index", "yes", "yes invalid",
                     $"yes {Guid.Empty}", $"yes {Guid.NewGuid()} extra", $"run {Guid.NewGuid()}" })
            Assert.False(InstallerCommands.TryParseResponse(line, out _, out _));
    }
}

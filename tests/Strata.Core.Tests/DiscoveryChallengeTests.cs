using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

// A synthetic challenge with an independently specified answer set.
// It does not estimate accuracy on installed software.
public sealed class DiscoveryChallengeTests
{
    [Fact]
    public void RecognizesOnlyTheEightLabeledProductDirectories()
    {
        var root = Directory.CreateTempSubdirectory("StrataChallenge-");
        try
        {
            var positive = new Dictionary<string, string[]>
            {
                ["Writer"] = ["Writer.exe"],
                ["Orion"] = [@"bin\Orion.exe", "Updater.exe", @"bin\UnityPlayer.dll"],
                ["Quartz"] = [@"bin\x64\Quartz.exe", @"bin\x64\Engine.dll"],
                ["Mica"] = [@"bin\arm64\Start.exe"],
                ["Aurora"] = ["Aurora.exe", "Helper.exe", "Uninstall.exe"],
                ["Photo Suite"] = ["Photo.exe", "Draw.exe", "unins000.exe"],
                ["Orbit"] = ["Orbit.exe", "OrbitUpdater.exe"],
                ["Text Lab"] = ["TextLab.exe", "settings.json"]
            };
            var negative = new Dictionary<string, string[]>
            {
                ["Distribution"] = ["AcmeSetup.exe", "AcmeUpdater.exe"],
                ["Logs"] = ["sample.log", "settings.json"],
                ["Removed"] = ["unins000.exe"],
                ["Scratch"] = ["notes.exe.txt"],
                ["Archives"] = [@"Old\Old.exe"],
                ["Addons"] = ["Helper.exe", "plugin.dll"],
                ["Build"] = ["Alpha.exe", "Beta.exe"],
                ["SupportOnly"] = [@"Updater\Updater.exe"]
            };
            foreach (var (name, files) in positive.Concat(negative))
            foreach (var file in files)
            {
                var full = Path.Combine(root.FullName, name, file);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, "");
            }

            var expected = positive.Keys.Select(name => Path.Combine(root.FullName, name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var result = ApplicationDiscovery.Discover(new[] { root.FullName });
            Assert.True(expected.SetEquals(result.Library.Products.Keys));
            var photo = Assert.Single(result.Entries, e => e.Path == Path.Combine(root.FullName, "Photo Suite"));
            Assert.Equal(DiscoveryStatus.Installed, photo.Status);
            Assert.True(photo.Ambiguous);
            Assert.Null(photo.MainExecutable);
            var build = Assert.Single(result.Entries, e => e.Path == Path.Combine(root.FullName, "Build"));
            Assert.Equal(DiscoveryStatus.InsufficientEvidence, build.Status);
        }
        finally { root.Delete(recursive: true); }
    }
}

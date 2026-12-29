using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogLaunchTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("StrataLaunch-");

    [Fact]
    public async Task LaunchStartsOnlySelectedCopyWithoutArguments()
    {
        var project = root.CreateSubdirectory("project").FullName;
        File.WriteAllText(Path.Combine(project, "Dummy.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <UseAppHost>true</UseAppHost>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(project, "Program.cs"), """
            using System;
            using System.IO;
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "launch-marker.txt"), args.Length.ToString());
            """);
        using var build = Process.Start(new ProcessStartInfo
        {
            FileName = "dotnet",
            ArgumentList = { "build", Path.Combine(project, "Dummy.csproj"), "--nologo", "--output", Path.Combine(root.FullName, "output") },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Could not build test fixture.");
        var stdout = build.StandardOutput.ReadToEndAsync();
        var stderr = build.StandardError.ReadToEndAsync();
        await build.WaitForExitAsync();
        Assert.True(build.ExitCode == 0, (await stdout) + (await stderr));

        var copies = root.CreateSubdirectory("copies");
        var first = copies.CreateSubdirectory("first").FullName;
        var second = copies.CreateSubdirectory("second").FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(root.FullName, "output")))
        {
            File.Copy(file, Path.Combine(first, Path.GetFileName(file)));
            File.Copy(file, Path.Combine(second, Path.GetFileName(file)));
        }
        var catalog = Path.Combine(root.FullName, "catalog.json");
        CatalogStore.Initialize(catalog);
        var a = CatalogStore.Add(catalog, first, "Dummy.exe");
        var b = CatalogStore.Add(catalog, second, "Dummy.exe");
        CatalogStore.Edit(catalog, b.Id, new(DisplayName: "Second"));
        _ = ApplicationDiscovery.Discover(copies.FullName);
        Assert.False(File.Exists(Path.Combine(first, "launch-marker.txt")));
        Assert.False(File.Exists(Path.Combine(second, "launch-marker.txt")));

        using var launched = CatalogStore.Launch(catalog, b.Id);
        if (!launched.WaitForExit(20000))
        {
            launched.Kill(entireProcessTree: true);
            throw new TimeoutException("Test fixture did not exit.");
        }
        Assert.Equal(0, launched.ExitCode);
        Assert.False(File.Exists(Path.Combine(first, "launch-marker.txt")));
        Assert.Equal("0", File.ReadAllText(Path.Combine(second, "launch-marker.txt")));

        File.Delete(Path.Combine(second, "Dummy.exe"));
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Launch(catalog, b.Id));
        Assert.False(File.Exists(Path.Combine(first, "launch-marker.txt")));

        File.WriteAllText(Path.Combine(first, "Dummy.exe"), "replacement");
        Assert.Throws<InvalidOperationException>(() => CatalogStore.Launch(catalog, a.Id));
        Assert.False(File.Exists(Path.Combine(first, "launch-marker.txt")));
    }

    public void Dispose() => root.Delete(true);
}

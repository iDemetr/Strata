using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedProductEvidenceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    // Fictional paths are strings only. No filesystem adapter is used.
    private sealed class Model
    {
        private readonly Dictionary<string, IndexEntry> entries = new(StringComparer.OrdinalIgnoreCase);
        internal readonly string[] Roots = [@"Q:\Fiction", @"R:\Fiction"];

        internal void Folder(string path)
        {
            if (entries.ContainsKey(path)) return;
            if (!Roots.Contains(path, StringComparer.OrdinalIgnoreCase))
                Folder(Path.GetDirectoryName(path)!);
            entries.Add(path, new(path, true, null, Now, false));
        }

        internal void File(string folder, string name, bool stale = false)
        {
            Folder(folder);
            var path = Path.Combine(folder, name);
            entries.Add(path, new(path, false, Now, Now, stale, 10));
        }

        internal Dictionary<string, IndexedRecognitionEvidence> Results() =>
            IndexedRecognition.Build(new(1, Roots, entries.Values.ToArray(), [], Now))
                .ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void NativeSidecarsAreExactPathEvidenceAndNeverConfirmAProduct()
    {
        var m = new Model();
        var a = @"Q:\Fiction\Portable";
        var b = @"R:\Fiction\Portable";
        m.File(a, "Portable.exe");
        m.File(a, "Portable.exe.manifest");
        m.File(a, "Portable.exe.config");
        m.File(b, "Portable.exe");
        m.File(b, "Other.exe.manifest");
        var results = m.Results();
        Assert.Contains("ExecutableManifestSidecar", results[a].Reasons);
        Assert.Contains("ExecutableConfigSidecar", results[a].Reasons);
        Assert.Contains("ExecutableSidecarPair", results[a].Reasons);
        Assert.DoesNotContain("ExecutableManifestSidecar", results[b].Reasons);
        Assert.DoesNotContain("ExecutableConfigSidecar", results[b].Reasons);
        Assert.NotEqual(IndexedRecognitionKind.ProductCandidate, results[a].Classification);
        Assert.Null(results[a].MainExecutable);
        Assert.Null(results[b].MainExecutable);
    }

    [Fact]
    public void VersionSiblingsRequireSameParentAndExecutableName()
    {
        var m = new Model();
        var a = @"Q:\Fiction\Suite\1.0";
        var b = @"Q:\Fiction\Suite\2.0";
        var other = @"R:\Fiction\Suite\1.0";
        m.File(a, "Editor.exe");
        m.File(b, "Editor.exe");
        m.File(other, "Editor.exe");
        var results = m.Results();
        Assert.Contains("VersionSiblingExecutable", results[a].Reasons);
        Assert.Contains("VersionSiblingExecutable", results[b].Reasons);
        Assert.DoesNotContain("VersionSiblingExecutable", results[other].Reasons);
        Assert.Null(results[a].MainExecutable);
        Assert.Null(results[b].MainExecutable);
        var separated = new Model();
        separated.Roots[0] = a;
        separated.Roots[1] = b;
        separated.File(a, "Editor.exe");
        separated.File(b, "Editor.exe");
        var separateResults = separated.Results();
        Assert.DoesNotContain("VersionSiblingExecutable", separateResults[a].Reasons);
        Assert.DoesNotContain("VersionSiblingExecutable", separateResults[b].Reasons);
        var overlapping = new Model();
        overlapping.Roots[0] = @"Q:\Fiction\Suite";
        overlapping.Roots[1] = b;
        overlapping.File(a, "Editor.exe");
        overlapping.File(b, "Editor.exe");
        var overlappingResults = overlapping.Results();
        Assert.DoesNotContain("VersionSiblingExecutable", overlappingResults[a].Reasons);
        Assert.DoesNotContain("VersionSiblingExecutable", overlappingResults[b].Reasons);
    }

    [Fact]
    public void UtilityAndHelperSidecarsDoNotResolveConflictingLaunchTargets()
    {
        var m = new Model();
        var utility = @"Q:\Fiction\Updater";
        var conflict = @"Q:\Fiction\Suite";
        m.File(utility, "updater.exe");
        m.File(utility, "updater.exe.manifest");
        m.File(utility, "updater.exe.config");
        m.File(conflict, "Editor.exe");
        m.File(conflict, "Viewer.exe");
        m.File(conflict, "helper.exe");
        m.File(conflict, "helper.exe.manifest");
        m.File(conflict, "helper.exe.config");
        var results = m.Results();
        Assert.Contains("MaintenanceOnly", results[utility].Reasons);
        Assert.Null(results[utility].MainExecutable);
        Assert.Null(results[conflict].MainExecutable);
        Assert.Equal(IndexedRecognitionKind.Unresolved, results[conflict].Classification);
        Assert.DoesNotContain(results[conflict].Executables.Where(e => !e.Path.EndsWith("helper.exe",
            StringComparison.OrdinalIgnoreCase)), e => e.Evidence.Any(t => t.Contains("Adjacent executable")));
    }

    [Fact]
    public void ManagedPromotionRequiresExactFolderStemOutsideTechnicalContexts()
    {
        var m = new Model();
        var good = @"Q:\Fiction\Editor";
        var mismatch = @"Q:\Fiction\Portable";
        var technical = new[]
        {
            @"Q:\Fiction\SDK\Editor", @"Q:\Fiction\Modules\Editor",
            @"Q:\Fiction\Assets\Editor", @"Q:\Fiction\Shared\Editor",
            @"Q:\Fiction\node_modules\Editor", @"Q:\Fiction\Mods\Editor"
        };
        void Bundle(string folder, string stem)
        {
            m.File(folder, stem + ".exe");
            m.File(folder, stem + ".dll");
            m.File(folder, stem + ".runtimeconfig.json");
        }
        Bundle(good, "Editor");
        Bundle(mismatch, "Editor");
        foreach (var folder in technical) Bundle(folder, "Editor");
        var results = m.Results();
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, results[good].Classification);
        Assert.Equal(Path.Combine(good, "Editor.exe"), results[good].MainExecutable);
        Assert.Contains("ManagedStemMismatch", results[mismatch].Reasons);
        Assert.Null(results[mismatch].MainExecutable);
        foreach (var folder in technical)
        {
            Assert.Contains("TechnicalContext", results[folder].Reasons);
            Assert.Equal(IndexedRecognitionKind.Unresolved, results[folder].Classification);
            Assert.Null(results[folder].MainExecutable);
        }
    }

    [Fact]
    public void DiscoveryAndIndexUseTheSameManagedContextRules()
    {
        foreach (var (folder, stem, promoted) in new[]
        {
            (@"Q:\Fiction\Editor", "Editor", true),
            (@"Q:\Fiction\Portable", "Editor", false),
            (@"Q:\Fiction\SDK\Editor", "Editor", false)
        })
        {
            var files = new[] { ".exe", ".dll", ".runtimeconfig.json" }
                .Select(s => new CandidateFile(Path.Combine(folder, stem + s), true)).ToArray();
            var recognized = ApplicationDiscovery.Recognize(new CandidateFolder(folder, files));
            Assert.Equal(promoted, recognized.Status != DiscoveryStatus.InsufficientEvidence);
            Assert.Equal(promoted, recognized.MainExecutable != null);
            Assert.NotEmpty(recognized.ProductHypotheses);
        }
    }

    [Fact]
    public void TechnicalNamesDoNotSuppressIndependentMarkersOrNativeCandidates()
    {
        var m = new Model();
        var game = @"Q:\Fiction\Shared\Orbit";
        var installed = @"Q:\Fiction\SDK\Vector";
        var native = @"Q:\Fiction\vendor";
        m.File(game, "Orbit.exe");
        m.File(game, "UnityPlayer.dll");
        m.File(installed, "Vector.exe");
        m.File(installed, "unins000.exe");
        m.File(native, "vendor.exe");
        var results = m.Results();
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, results[game].Classification);
        Assert.Equal(Path.Combine(game, "Orbit.exe"), results[game].MainExecutable);
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, results[installed].Classification);
        Assert.Equal(Path.Combine(installed, "Vector.exe"), results[installed].MainExecutable);
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, results[native].Classification);
        var nativeDiscovery = ApplicationDiscovery.Recognize(new CandidateFolder(native,
            [new CandidateFile(Path.Combine(native, "vendor.exe"), true)]));
        Assert.Equal(DiscoveryStatus.FolderRunnable, nativeDiscovery.Status);
        Assert.Contains("TechnicalContext", results[native].Reasons);
    }

    [Fact]
    public void IndependentGameAndInstallerMarkersPreserveUniqueCandidates()
    {
        var m = new Model();
        var game = @"Q:\Fiction\Orbit";
        var installed = @"Q:\Fiction\Vector";
        m.File(game, "Orbit.exe");
        m.File(game, "UnityPlayer.dll");
        m.File(installed, "Vector.exe");
        m.File(installed, "unins000.exe");
        var results = m.Results();
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, results[game].Classification);
        Assert.Equal(Path.Combine(game, "Orbit.exe"), results[game].MainExecutable);
        Assert.Equal(IndexedRecognitionKind.ProductCandidate, results[installed].Classification);
        Assert.Equal(Path.Combine(installed, "Vector.exe"), results[installed].MainExecutable);
    }

    [Fact]
    public void StaleSidecarsAndSiblingsDoNotCorroborateCurrentEvidence()
    {
        var m = new Model();
        var a = @"Q:\Fiction\Suite\1.0";
        var b = @"Q:\Fiction\Suite\2.0";
        m.File(a, "Editor.exe");
        m.File(a, "Editor.exe.manifest", true);
        m.File(b, "Editor.exe", true);
        var results = m.Results();
        Assert.DoesNotContain("ExecutableManifestSidecar", results[a].Reasons);
        Assert.DoesNotContain("VersionSiblingExecutable", results[a].Reasons);
        Assert.Null(results[a].MainExecutable);
    }
}


using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  Атом — минимальная смысловая единица внутри сегмента пути
// ─────────────────────────────────────────────────────────────────────────────

internal enum AtomKind { Name, Version, Channel, Arch }

internal readonly record struct PathAtom
{
    public AtomKind Kind { get; init; }
    public string Raw { get; init; }
    public string Normal { get; init; }   // нормализованное имя
    public Version? Version { get; init; }
    public Architecture? Arch { get; init; }

    public override string ToString() => $"{Kind}:{Normal}";
}

// ─────────────────────────────────────────────────────────────────────────────
//  Токенизатор: сегмент пути → список атомов
//
//  Порядок правил важен: более конкретные — раньше.
// ─────────────────────────────────────────────────────────────────────────────

internal static class SegmentTokenizer
{
    // "v3.5", "v10", "v1.2.3"
    static readonly Regex RxVersionPrefix =
        new(@"^v(\d+(?:\.\d+)*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "jre1.8.0_471", "jdk-23", "node-20.11.0"  — имя + версия в одном сегменте
    static readonly Regex RxNameVersion =
        new(@"^([A-Za-z][A-Za-z0-9]*?)[-_\.](\d+(?:[._]\d+)*)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Хешированный суффикс WindowsApps: "Microsoft.Edge.Stable_139.0.3405.102_neutral__8wekyb3d8bbwe"
    static readonly Regex RxWindowsApp =
        new(@"^([^.]+)\.([^_]+)_(\d+(?:\.\d+)*)_([^_]*)__\S+$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static readonly HashSet<string> KnownArch =
        new(StringComparer.OrdinalIgnoreCase) { "x64", "x86", "arm64", "arm", "amd64" };

    static readonly HashSet<string> KnownChannels =
        new(StringComparer.OrdinalIgnoreCase) { "stable", "beta", "dev", "canary", "nightly", "preview", "lts", "latest" };

    // ── публичный вход ────────────────────────────────────────────────────────

    /// <summary>Разбить один сегмент пути на атомы.</summary>
    public static IReadOnlyList<PathAtom> Tokenize(string segment)
    {
        // 1. WindowsApps: Namespace.Product_Version_Channel__hash
        var wam = RxWindowsApp.Match(segment);
        if (wam.Success)
        {
            return new[]
            {
                Name(wam.Groups[1].Value),                       // Namespace / Vendor
                Name(wam.Groups[2].Value),                       // Product
                Ver(wam.Groups[3].Value),                        // Version
                Channel(wam.Groups[4].Value)                     // Channel (neutral / x64 / ...)
            };
        }

        // 2. Чистая версия
        if (Version.TryParse(segment, out var v))
            return new[] { Ver(segment, v) };

        // 3. "v3.5" → Version
        var vm = RxVersionPrefix.Match(segment);
        if (vm.Success)
            return new[] { Ver(vm.Groups[1].Value) };

        // 4. Известная arch
        if (KnownArch.Contains(segment))
            return new[] { Arch(segment) };

        // 5. Известный channel
        if (KnownChannels.Contains(segment))
            return new[] { Channel(segment) };

        // 6. Channel по правилам детекции (Stable/Beta/...) — делегируем существующему правилу
        if (DetectionRules.DetectorBranch.Match(segment, out var branchMatches))
            return new[] { Channel(branchMatches[0].Value) };

        // 7. "jre1.8.0_471", "jdk-23" — имя + версия
        var nvm = RxNameVersion.Match(segment);
        if (nvm.Success && Version.TryParse(nvm.Groups[2].Value.Replace('_', '.'), out var nv))
        {
            return new[]
            {
                Name(nvm.Groups[1].Value),
                Ver(nv.ToString(), nv)
            };
        }

        // 8. Просто имя
        return new[] { Name(segment) };
    }

    // ── фабричные хелперы ─────────────────────────────────────────────────────

    static PathAtom Name(string raw) => new()
    {
        Kind = AtomKind.Name,
        Raw = raw,
        Normal = Tokenizer.NormalizeName(raw)
    };

    static PathAtom Ver(string raw, Version? parsed = null)
    {
        Version.TryParse(raw, out var v);
        return new()
        {
            Kind = AtomKind.Version,
            Raw = raw,
            Normal = raw,
            Version = parsed ?? v
        };
    }

    static PathAtom Channel(string raw) => new()
    {
        Kind = AtomKind.Channel,
        Raw = raw,
        Normal = raw.ToLowerInvariant()
    };

    static PathAtom Arch(string raw) => new()
    {
        Kind = AtomKind.Arch,
        Raw = raw,
        Normal = raw.ToLowerInvariant(),
        Arch = raw.ToLowerInvariant() switch
        {
            "x64" or "amd64" => Architecture.X64,
            "x86" => Architecture.X86,
            "arm64" => Architecture.Arm64,
            "arm" => Architecture.Arm,
            _ => null
        }
    };
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.TopologyAnalyzer;

// ─────────────────────────────────────────────────────────────────────────────
//  Токенизатор: сегмент пути → список атомов
//
//  Порядок правил важен: более конкретные — раньше.
// ─────────────────────────────────────────────────────────────────────────────

class CachingTokenizer
{
    ConcurrentDictionary<string, IReadOnlyList<PathAtom>> Cache = new();

    internal void Set(string key, IReadOnlyList<PathAtom> value)
    {
        Cache.TryAdd(key, value);
    }

    internal bool TryGet(string key, out IReadOnlyList<PathAtom>? value)
    {
        return Cache.TryGetValue(key, out value);
    }

    internal void Flush()
    {
        Cache.Clear();
    }
}

internal static class SegmentTokenizer
{
    static CachingTokenizer CachingTokenizer { get; } = new();

    // ── публичный вход ────────────────────────────────────────────────────────

    /// <summary>
    /// Генератор атомов пути 
    /// </summary>
    /// <param name="segments"></param>
    /// <returns></returns>
    public static IEnumerable<PathAtom> Generate(string[] segments)
    {
        for (int depth = 0; depth < segments.Length; depth++)
            foreach (var atom in Tokenize(segments[depth], depth))
                yield return atom;
    }

    /// <summary>
    /// Разбивает один сегмент пути на атомы.
    /// Распознает версию, архитектуру, ветку
    /// </summary>
    /// <param name="segment"></param>
    /// <param name="id"></param>
    /// <returns></returns>
    public static IReadOnlyList<PathAtom> Tokenize(string segment, int id)
    {
        if(CachingTokenizer.TryGet(segment, out var cache))
        {
            return cache;
        }

        var val = TokenizeInternal(segment, id);
        CachingTokenizer.Set(segment, val);
        return val;
    }

    static List<PathAtom> TokenizeInternal(string segment, int id)
    {
        var task = segment;
        var res = new List<PathAtom>(4);

        while (!string.IsNullOrWhiteSpace(task))
        {
            // 1. Чистая версия или "v3.5" → Version
            if (Tokenizer.TryGetVersion(task, out var vers, out var raw))
            {
                var strVer = vers.Replace('_', '.');
                res.Add(PathAtom.AsVer(strVer, id));
                task = task.Replace(raw, "");
                continue;
            }
            // 2. Arch по правилам детекции
            if (DetectionRules.DetectorArch.Match(task, out var archMatches))
            {
                var arch = archMatches[0].Value;
                res.Add(PathAtom.AsArch(arch, id));
                task = task.Replace(arch, "");
                continue;
            }
            // 3. Channel по правилам детекции
            if (DetectionRules.DetectorBranch.Match(task, out var branchMatches))
            {
                res.Add(PathAtom.AsChannel(branchMatches[0].Value, id));
                task = task.Replace(branchMatches[0].Value, "");
                continue;
            }

            // 4. Просто имя
            res.Add(PathAtom.AsName(task, id));
            break;
        }
        res.Reverse();
        return res;
    }
}

internal static class WindowasAppTokenizer
{
    // Хешированный суффикс WindowsApps: "Microsoft.Edge.Stable_139.0.3405.102_neutral__8wekyb3d8bbwe"
    // Vendor.Product.Channel_Version_Arch__hash
    static readonly WindowsAppRx RxWindowsApp = new();
    static CachingTokenizer CachingTokenizer { get; } = new();

    public static IReadOnlyList<PathAtom>? Tokenize(string segment, int id)
    {
        //if (CachingTokenizer.TryGet(segment, out var cache))
        //{
        //    return cache;
        //}

        var val = TokenizeInternal(segment, id);
        //CachingTokenizer.Set(segment, val);
        return val;
    }

    static List<PathAtom>? TokenizeInternal(string segment, int id)
    {
        var wam = RxWindowsApp.Match(segment);
        if (wam.Success)
        {
            List<PathAtom> atoms = new(4);

            var pub = WindowsAppRx.GetPublisher(wam);
            var name = WindowsAppRx.GetName(wam);
            var channel = WindowsAppRx.GetChannel(wam);
            var arch = WindowsAppRx.GetArch(wam);

            if (pub is not null)
                atoms.Add(PathAtom.AsName(pub, id));                                // Namespace / Vendor

            if (channel is not null)
            {
                if (DetectionRules.DetectorBranch.Match(channel, out var matches))
                {
                    channel = matches[0].Value;
                }
                else
                {
                    name = $"{name}.{channel}";
                }
            }

            atoms.Add(PathAtom.AsName(name, id));                                   // Product
            atoms.Add(PathAtom.AsVer(WindowsAppRx.GetVersion(wam), id));            // Version

            if (channel is not null)
                atoms.Add(PathAtom.AsChannel(channel, id));                         // Channel

            if (arch is not null)
                atoms.Add(PathAtom.AsArch(arch, id));                               // Architecture

            return atoms;
        }
        Debugger.Break();
        return null;
    }
}
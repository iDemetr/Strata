
using System.Runtime.InteropServices;

using CORE.Helpers;

namespace CORE.SystemWatcher.TopologyAnalyzer;

// ─────────────────────────────────────────────────────────────────────────────
//  Атом — минимальная смысловая единица внутри сегмента пути
// ─────────────────────────────────────────────────────────────────────────────

internal enum AtomKind { Name, Version, Channel, Arch }


internal readonly record struct PathAtom
{
    public int SegIdx { get; init; }
    public AtomKind Kind { get; init; }
    public string Raw { get; init; }
    public string Normal { get; init; }   // нормализованное имя
    public Version? Version { get; init; }
    public Architecture? Arch { get; init; }

    public override string ToString() => $"{Kind}:{Normal}";

    // ── фабричные хелперы ─────────────────────────────────────────────────────

    internal static PathAtom AsName(string raw, int id) => new()
    {
        SegIdx = id,
        Kind = AtomKind.Name,
        Raw = raw,
        Normal = Tokenizer.NormalizeName(raw)
    };

    internal static PathAtom AsVer(string raw, int id, Version? parsed = null)
    {
        return new()
        {
            SegIdx = id,
            Kind = AtomKind.Version,
            Raw = raw,
            Version = parsed ?? Tokenizer.ToVersion(raw)
        };
    }

    internal static PathAtom AsChannel(string raw, int id) => new()
    {
        SegIdx = id,
        Kind = AtomKind.Channel,
        Raw = raw,
        Normal = raw.ToLowerInvariant()
    };

    internal static PathAtom AsArch(string raw, int id) => new()
    {
        SegIdx = id,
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

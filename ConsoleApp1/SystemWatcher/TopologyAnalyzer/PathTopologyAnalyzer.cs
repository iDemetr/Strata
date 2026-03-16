
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ConsoleApp1.SystemWatcher.TopologyAnalyzer;

// ─────────────────────────────────────────────────────────────────────────────
//  PathTopology
//
//  Фаза 1: определяет топологию по плоскому списку атомов всего пути.
//  Фаза 2: генерирует упорядоченную цепочку ArtifactDescriptor.
//
//  Порядок цепочки всегда: Namespace → Product → Release? → Artifact → Component? → Release? → Artifact
// ─────────────────────────────────────────────────────────────────────────────

class BuildingState
{
    internal List<ArtifactDescriptor> chain = [];

    internal string? nsName = null;
    internal string? prodName = null;
    internal string? compName = null;
    internal int compSegIdx = -1;
    internal Version? vers = null;
    internal string? channel = null;
    internal Architecture? arch = null;
}

internal static class PathTopology
{
    /// <summary>
    /// Разобрать RelativePath (относительно корня репозитория, например Program Files)
    /// в цепочку дескрипторов.
    /// </summary>
    public static IReadOnlyList<ArtifactDescriptor> Analyze(in string relativePath, in string fullPath)
    {
        var segments = Tokenizer.SplitPath(relativePath);

        // Собираем плоский список атомов по всем сегментам,
        // запоминая к какому сегменту относится каждый атом
        var atoms = new List<PathAtom>();

        for (int depth = 0; depth < segments.Length; depth++)
            foreach (var atom in SegmentTokenizer.Tokenize(segments[depth], depth))
                atoms.Add(atom);

        return BuildChain([.. atoms], segments, fullPath);
    }

    // ── основной алгоритм ─────────────────────────────────────────────────────

    static List<ArtifactDescriptor> BuildChain(in PathAtom[] atoms, in string[] segments, in string fullPath)
    {
        var state = new BuildingState();
        foreach (var atom in atoms)
        {
            BuildingMashine(atom, state);
        }

        ProductChecker(state);

        if (state.compName is null)
            ReleaseChecker(state);

        string artifactPath = state.compSegIdx == -1 ? fullPath : BuildPathUpTo(fullPath, segments, state.compSegIdx);
        state.chain.Add(ArtifactDescriptorFabric.Artifact(artifactPath, state.arch));
        if (state.compName is not null)
        {
            state.chain.Add(ArtifactDescriptorFabric.Component(state.compName, fullPath, state.vers));
        }

        return state.chain;
    }

    // ── сборочная машина ──────────────────────────────────────────────────────

    static void BuildingMashine(in PathAtom atom, in BuildingState state)
    {
        switch (atom.Kind)
        {
            case AtomKind.Name: NameHandler(state, atom); ReleaseChecker(state); break;
            case AtomKind.Channel: ChannelHandler(state, atom); ProductChecker(state); break;
            case AtomKind.Version: VersionHandler(state, atom); ProductChecker(state); break;
            case AtomKind.Arch: ArchHandler(state, atom); break;
            default: throw new NotImplementedException();
        }
    }

    static void NameHandler(in BuildingState state, in PathAtom atom)
    {
        if (state.nsName is null)
        {
            state.nsName = atom.Normal;
            state.chain.Add(ArtifactDescriptorFabric.Ns(state.nsName));
        }
        else if (state.prodName is null)
        {
            state.prodName = atom.Normal;
            state.chain.Add(ArtifactDescriptorFabric.Product(state.prodName));
        }
        else //if (state.compName is null)
        {
            // Эвристика: если name[1] == name[2] → третий — не компонент, это артефакт
            // Если name[1] != name[2] → третий — Component
            var n1 = state.prodName;
            var n2 = atom.Normal;
            if (!string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase))
            {
                state.compName = n2;
                state.compSegIdx = atom.SegIdx;
            }
        }
        //else throw new NotImplementedException();
    }

    static void ChannelHandler(in BuildingState state, in PathAtom atom)
    {
        state.channel = atom.Normal;
    }

    static void VersionHandler(in BuildingState state, in PathAtom atom)
    {
        state.vers = atom.Version;
    }

    static void ArchHandler(in BuildingState state, in PathAtom atom)
    {
        state.arch = atom.Arch;
    }

    static void ReleaseChecker(in BuildingState state)
    {
        if (state.vers != null || state.channel != null)
        {
            state.chain.Add(ArtifactDescriptorFabric.Release(state.vers, state.channel));
            state.vers = null; state.channel = null;
        }
    }

    static void ProductChecker(in BuildingState state)
    {
        if (state.prodName is null)
        {
            state.prodName = state.nsName;
            state.chain.Add(ArtifactDescriptorFabric.Product(state.prodName));
        }
    }

    // ── хелперы для построения пути артефакта ─────────────────────────────────

    /// <summary>
    /// Восстанавливает полный путь по сегментам relativePath до индекса compSegIdx (не включая).
    /// Использует fullPath как базу для нахождения корня.
    /// </summary>
    static string BuildPathUpTo(in string fullPath, in IReadOnlyList<string> segments, in int compSegIdx)
    {
        // Ищем хвост relative path в fullPath и обрезаем до нужной глубины
        var tailSegments = segments.Take(compSegIdx);
        var tail = string.Join(Path.DirectorySeparatorChar, tailSegments);

        var idx = fullPath.LastIndexOf(tail, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return fullPath;

        return fullPath[..(idx + tail.Length)];
    }

}
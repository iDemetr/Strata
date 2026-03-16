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

internal static class PathTopology
{
    /// <summary>
    /// Разобрать RelativePath (относительно корня репозитория, например Program Files)
    /// в цепочку дескрипторов.
    /// </summary>
    public static IReadOnlyList<ArtifactDescriptor> Analyze(string relativePath, string fullPath)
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

    static List<ArtifactDescriptor> BuildChain(PathAtom[] atoms, string[] segments, string fullPath)
    {
        var chain = new List<ArtifactDescriptor>();

        // Извлекаем атомы по виду для удобного доступа
        var names = atoms.Where(a => a.Kind == AtomKind.Name).ToArray();
        var versions = atoms.Where(a => a.Kind == AtomKind.Version).ToArray();
        var channels = atoms.Where(a => a.Kind == AtomKind.Channel).ToArray();
        var arches = atoms.Where(a => a.Kind == AtomKind.Arch).ToArray();

        string? nsName = null;
        string? prodName = null;
        string? compName = null;
        // Путь к артефакту — всё до первой версии или компонентного сегмента
        string artifactPath = fullPath;
        // Версия и канал для Release (первые найденные)
        Version? releaseVersion = versions.FirstOrDefault().Version;
        string? releaseChannel = channels.FirstOrDefault().Normal;
        Architecture? releaseArch = arches.FirstOrDefault().Arch;

        if (versions.Length > 1 || channels.Length > 1 || arches.Length > 1)
            Debugger.Break();

        //// ── Топология 2: плоский продукт [Name] (один сегмент, нет вендора)
        //if (names.Length == 1 && versions.Length == 0 && segments.Length == 1)
        //{
        //    chain.Add(Ns(names[0].Normal));
        //    chain.Add(Prod(names[0].Normal));
        //    //chain.Add(Rel(releaseVersion, releaseChannel));
        //    chain.Add(Artifact(fullPath, releaseArch));
        //    return chain;
        //}

        // ── Топология 3: Name+Version в одном сегменте ("jre1.8.0_471")
        // Путь: один сегмент с двумя атомами [Name, Version]
        //if (segments.Length == 1 && names.Length == 1 && versions.Length == 1
        //    && atoms[0].SegIdx == atoms[1].SegIdx)
        //{
        //    var pName = names[0].Normal;
        //    chain.Add(ArtifactDescriptorFabric.Ns(pName));
        //    chain.Add(ArtifactDescriptorFabric.Prod(pName));
        //    chain.Add(ArtifactDescriptorFabric.Rel(releaseVersion, releaseChannel));
        //    chain.Add(ArtifactDescriptorFabric.Artifact(fullPath, releaseArch));
        //    return chain;
        //}

        switch (names.Length)
        {
            // ── [Name]: Namespace == Product
            case 1:
                nsName = names[0].Normal;
                prodName = names[0].Normal;
                break;

            // ── [Name, Name]: Vendor/Product  ИЛИ  Vendor/X/X (одно имя повторяется)
            case 2:
                // Vendor/X/X — последний сегмент дублирует предпоследний → не компонент
                // просто артефакт установки, компонент не генерируем
                nsName = names[0].Normal;
                prodName = names[1].Normal;
                break;

            // ── [Name, Name, Name]: Vendor/Product/Component  ИЛИ  Vendor/X/X + что-то лишнее
            case >= 3:
                nsName = names[0].Normal;
                prodName = names[1].Normal;

                // Эвристика: если name[1] == name[2] → третий — не компонент, это артефакт
                // Если name[1] != name[2] → третий — Component
                var n1 = names[1].Normal;
                var n2 = names[2].Normal;
                if (!string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase))
                    compName = n2;

                // Путь артефакта — до компонентного сегмента
                // (сегменты[0..segIdx_name2 - 1])
                var compSegIdx = names[2].SegIdx;
                if (compSegIdx > 0)
                {
                    artifactPath = BuildPathUpTo(fullPath, segments, compSegIdx);
                }
                break;
        }

        // ── генерируем цепочку ────────────────────────────────────────────────

        if (nsName != null)
            chain.Add(ArtifactDescriptorFabric.Ns(nsName));

        if (prodName != null)
            chain.Add(ArtifactDescriptorFabric.Product(prodName));

        if (releaseVersion != null || releaseChannel != null)
            chain.Add(ArtifactDescriptorFabric.Release(releaseVersion, releaseChannel));

        chain.Add(ArtifactDescriptorFabric.Artifact(artifactPath, releaseArch));

        if (compName != null)
        {
            // Компонент может иметь свою версию — берём вторую версию в атомах
            Version? compVer = versions.Length > 1 ? versions[1].Version : null;
            chain.Add(ArtifactDescriptorFabric.Component(compName, fullPath, compVer));
        }

        return chain;
    }

    // ── хелперы для построения пути артефакта ─────────────────────────────────

    /// <summary>
    /// Восстанавливает полный путь по сегментам relativePath до индекса compSegIdx (не включая).
    /// Использует fullPath как базу для нахождения корня.
    /// </summary>
    static string BuildPathUpTo(string fullPath, IReadOnlyList<string> segments, int compSegIdx)
    {
        // Ищем хвост relative path в fullPath и обрезаем до нужной глубины
        var tailSegments = segments.Take(compSegIdx);
        var tail = string.Join(Path.DirectorySeparatorChar, tailSegments);

        var idx = fullPath.LastIndexOf(tail, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return fullPath;

        return fullPath[..(idx + tail.Length)];
    }
}
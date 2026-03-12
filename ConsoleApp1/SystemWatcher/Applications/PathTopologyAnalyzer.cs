
using System.Runtime.InteropServices;

using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  PathTopology
//
//  Фаза 2: определяет топологию по плоскому списку атомов всего пути.
//  Фаза 3: генерирует упорядоченную цепочку ArtifactDescriptor.
//
//  Порядок цепочки всегда: Namespace → Product → Release? → Artifact → Component?
//  Наличие Release определяется снаружи (DetectionIntent), поэтому генерируем
//  всегда, а AppBuilder отфильтрует по необходимости.
// ─────────────────────────────────────────────────────────────────────────────

internal static class PathTopology
{
    /// <summary>
    /// Разобрать RelativePath (относительно корня репозитория, например Program Files)
    /// в цепочку дескрипторов.
    /// </summary>
    public static IReadOnlyList<ArtifactDescriptor> Analyze(
        string relativePath,
        string fullPath)
    {
        var segments = Tokenizer.SplitPath(relativePath);

        // Собираем плоский список атомов по всем сегментам,
        // запоминая к какому сегменту относится каждый атом
        var atoms = new List<(int segIdx, PathAtom atom)>();
        for (int i = 0; i < segments.Length; i++)
            foreach (var atom in SegmentTokenizer.Tokenize(segments[i]))
                atoms.Add((i, atom));

        return BuildChain(atoms, segments, fullPath);
    }

    // ── основной алгоритм ─────────────────────────────────────────────────────

    static IReadOnlyList<ArtifactDescriptor> BuildChain(
        List<(int segIdx, PathAtom atom)> atoms,
        string[] segments,
        string fullPath)
    {
        var chain = new List<ArtifactDescriptor>();

        // Извлекаем атомы по виду для удобного доступа
        var names = atoms.Where(a => a.atom.Kind == AtomKind.Name).ToList();
        var versions = atoms.Where(a => a.atom.Kind == AtomKind.Version).ToList();
        var channels = atoms.Where(a => a.atom.Kind == AtomKind.Channel).ToList();
        var arches = atoms.Where(a => a.atom.Kind == AtomKind.Arch).ToList();

        // Версия и канал для Release (первые найденные)
        Version? releaseVersion = versions.FirstOrDefault().atom.Version;
        string? releaseChannel = channels.FirstOrDefault().atom.Normal;
        Architecture? releaseArch = arches.FirstOrDefault().atom.Arch;

        // ── Топология 1: WindowsApps
        // Атомы [Vendor, Product, Version, Channel] из одного сегмента
        if (atoms.Count >= 3
            && atoms[0].segIdx == atoms[1].segIdx   // все из одного сегмента
            && atoms[1].segIdx == atoms[2].segIdx
            && names.Count >= 2
            && versions.Count >= 1)
        {
            chain.Add(Ns(names[0].atom.Normal));
            chain.Add(Prod(names[1].atom.Normal));
            chain.Add(Rel(releaseVersion, releaseChannel));
            chain.Add(Artifact(fullPath, releaseArch));
            return chain;
        }

        // ── Топология 2: плоский продукт [Name] (один сегмент, нет вендора)
        if (names.Count == 1 && versions.Count == 0 && segments.Length == 1)
        {
            chain.Add(Ns(names[0].atom.Normal));
            chain.Add(Prod(names[0].atom.Normal));
            chain.Add(Artifact(fullPath, releaseArch));
            return chain;
        }

        // ── Топология 3: Name+Version в одном сегменте ("jre1.8.0_471")
        // Путь: один сегмент с двумя атомами [Name, Version]
        if (segments.Length == 1 && names.Count == 1 && versions.Count == 1
            && atoms[0].segIdx == atoms[1].segIdx)
        {
            var pName = names[0].atom.Normal;
            chain.Add(Ns(pName));
            chain.Add(Prod(pName));
            chain.Add(Rel(releaseVersion, releaseChannel));
            chain.Add(Artifact(fullPath, releaseArch));
            return chain;
        }

        // Для оставшихся топологий путь имеет несколько сегментов.
        // Определяем Namespace и Product по именным атомам.

        string? nsName = null;
        string? prodName = null;
        string? compName = null;

        // Путь к артефакту — всё до первой версии или компонентного сегмента
        string artifactPath = fullPath;

        switch (names.Count)
        {
            // ── [Name]: Namespace == Product
            case 1:
                nsName = names[0].atom.Normal;
                prodName = names[0].atom.Normal;
                break;

            // ── [Name, Name]: Vendor/Product  ИЛИ  Vendor/X/X (одно имя повторяется)
            case 2:
                {
                    nsName = names[0].atom.Normal;
                    prodName = names[1].atom.Normal;

                    // Vendor/X/X — последний сегмент дублирует предпоследний → не компонент
                    // просто артефакт установки, компонент не генерируем
                    break;
                }

            // ── [Name, Name, Name]: Vendor/Product/Component  ИЛИ  Vendor/X/X + что-то лишнее
            case >= 3:
                {
                    nsName = names[0].atom.Normal;
                    prodName = names[1].atom.Normal;

                    // Эвристика: если name[1] == name[2] → третий — не компонент, это артефакт
                    // Если name[1] != name[2] → третий — Component
                    var n1 = names[1].atom.Normal;
                    var n2 = names[2].atom.Normal;
                    if (!string.Equals(n1, n2, StringComparison.OrdinalIgnoreCase))
                        compName = n2;

                    // Путь артефакта — до компонентного сегмента
                    // (сегменты[0..segIdx_name2 - 1])
                    var compSegIdx = names[2].segIdx;
                    if (compSegIdx > 0)
                    {
                        artifactPath = BuildPathUpTo(fullPath,
                            segments, compSegIdx);
                    }
                    break;
                }
        }

        // ── генерируем цепочку ────────────────────────────────────────────────

        if (nsName != null)
            chain.Add(Ns(nsName));

        if (prodName != null)
            chain.Add(Prod(prodName));

        if (releaseVersion != null || releaseChannel != null)
            chain.Add(Rel(releaseVersion, releaseChannel));

        chain.Add(Artifact(artifactPath, releaseArch));

        if (compName != null)
        {
            // Компонент может иметь свою версию — берём вторую версию в атомах
            Version? compVer = versions.Count > 1 ? versions[1].atom.Version : null;
            chain.Add(Comp(compName, fullPath, compVer));
        }

        return chain;
    }

    // ── хелперы для построения пути артефакта ─────────────────────────────────

    /// <summary>
    /// Восстанавливает полный путь по сегментам relativePath до индекса compSegIdx (не включая).
    /// Использует fullPath как базу для нахождения корня.
    /// </summary>
    static string BuildPathUpTo(string fullPath, string[] segments, int compSegIdx)
    {
        // Ищем хвост relative path в fullPath и обрезаем до нужной глубины
        var tailSegments = segments[..compSegIdx];
        var tail = string.Join(Path.DirectorySeparatorChar, tailSegments);

        var idx = fullPath.LastIndexOf(tail, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return fullPath;

        return fullPath[..(idx + tail.Length)];
    }

    // ── фабрики дескрипторов ──────────────────────────────────────────────────

    static ArtifactDescriptor Ns(string name) => new()
    {
        Role = DescriptorRole.Namespace,
        Name = name
    };

    static ArtifactDescriptor Prod(string name) => new()
    {
        Role = DescriptorRole.Product,
        Name = name
    };

    static ArtifactDescriptor Rel(Version? version, string? channel) => new()
    {
        Role = DescriptorRole.Release,
        Version = version,
        Channel = channel ?? string.Empty
    };

    static ArtifactDescriptor Artifact(string path, Architecture? arch) => new()
    {
        Role = DescriptorRole.Artifact,
        Path = path,
        Arch = arch
    };

    static ArtifactDescriptor Comp(string name, string path, Version? version) => new()
    {
        Role = DescriptorRole.Component,
        Name = name,
        Path = path,
        Version = version
    };
}
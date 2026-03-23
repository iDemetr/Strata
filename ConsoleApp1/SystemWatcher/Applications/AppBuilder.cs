
using System.Diagnostics;

using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.TopologyAnalyzer;
using ConsoleApp1.SystemWatcher.Applications.Assembly;

namespace ConsoleApp1.SystemWatcher.Applications;

// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
//  AppBuilder
//
//  Потребляет коллекцию DetectionResult и собирает из них дерево:
//  Namespace → Product → Release → ReleaseArtifact → Component
//          |         |
//          |         | → ProductArtifact (без Release)
//          |
//          | → NSArtifact (Orphan)
//
//  Состояние хранится внутри AppLibrary, поэтому Build() можно вызывать инкрементально.
// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>
/// 
/// </summary>
class AppBuildingState()
{
    internal ArtifactDescriptor Desc;

    internal Namespace? ns = null;
    internal Product? product = null;
    internal Release? release = null;
    internal ArtifactBase? artifact = null;

    internal string? nsKey = null;
    internal string? productKey = null;
    internal string? releaseKey = null;

    internal string currentPath;
    internal string fullPath { get; init; }

    internal bool isEnd;
    internal bool isBuildNew { get; init; }

    internal BuildIntent intent { get; init; }
    internal TypeArtifact artifactType { get; init; }
    internal TypeEntity entityType { get; init; }
    internal TypeEntity compEntityType { get; init; }
}

internal sealed class AppBuilder
{
    // ── зависимости ─────────────────────────────────────────────────────────────────────────────────────────────────

    readonly AppIndexer _indexer;
    readonly AppLibrary _library;
    readonly AppSignatureParsersFactory _parsers = new();

    // ── конструктор ─────────────────────────────────────────────────────────────────────────────────────────────────

    internal AppBuilder(AppIndexer indexer, AppLibrary library)
    {
        _indexer = indexer;
        _library = library;

        _parsers.Register(new WindowsAppsParser());
        _parsers.Register(new ScoopParser());
        // DefaultParser используется как fallback внутри фабрики
    }

    // ── основной метод ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 
    /// </summary>
    /// <param name="detections"></param>
    public void Build(IEnumerable<DetectionResult> detections)
    {
        foreach (var detection in detections)
        {
            // ── контекст сборки ──────────────────────────────────────────────────────────────────────────────────────
            var state = new AppBuildingState()
            {
                intent = DetectionIntent.Resolve(detection.Type),
                // Применяем маппинг TypeDetection → TypeArtifact / TypeEntity
                artifactType = TypeConversions.ToArtifact(detection.Type),
                entityType = TypeConversions.ToEntity(detection.Type),
                compEntityType = TypeConversions.ComponentEntity(detection.Type),

                fullPath = detection.Evidence.Path,
                // Позволяем генератору порождать новые сущности
                isBuildNew = true
            };

            var chain = _parsers.Parse(detection.Evidence);
            if(!BuildingMachine(state, chain))
            {
                Debugger.Break();
            }
        }
    }

    /// <summary>
    /// Связывает совпадающие файловые артифакты с инициализированными программами
    /// </summary>
    /// <param name="paths">Коллекция путей, на которые не сработали детекторы - пытаемся тоже заграбить по приложениям</param>
    public void Bonding(IEnumerable<DirectoryEvidence> paths, out List<DirectoryEvidence> remains)
    {
        remains = [];
        foreach (var dir in paths)
        {
            var chain = _parsers.Parse(dir);

            // ── контекст сборки ─────────────────────────────────────────────────────────────────────────────────────
            var state = new AppBuildingState()
            {
                intent = chain.Any(x => x.Role is DescriptorRole.Component) ? BuildIntent.Component :
                         chain.Any(x => x.Role is DescriptorRole.Release) ? BuildIntent.ReleaseArtifact :
                         chain.Any(x => x.Role is DescriptorRole.Product) ? BuildIntent.ProductArtifact : 
                         BuildIntent.Orphan,

                artifactType = TypeArtifact.Unknow,
                entityType = TypeEntity.Unknow,
                compEntityType = TypeEntity.Unknow,

                fullPath = dir.Path,
                // Не позволяем генератору порождать новые сущности
                isBuildNew = false
            };

            if (!BuildingMachine(state, chain))
            {
                remains.Add(dir);
            }
        }
    }

    // ── сборочная машина ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 
    /// </summary>
    /// <param name="detection"></param>
    /// <param name="state"></param>
    /// <param name="chain"></param>
    bool BuildingMachine(AppBuildingState state, IReadOnlyList<ArtifactDescriptor> chain)
    {
        bool isHanded = false;
        foreach (var descriptor in chain)
        {
            state.Desc = descriptor;
            state.currentPath = descriptor.Path ?? state.fullPath;
            state.isEnd = descriptor.Path == state.fullPath;

            switch (descriptor.Role)
            {
                case DescriptorRole.Namespace:
                    isHanded = NamespaceHandler(state);
                    break;

                case DescriptorRole.Product:
                    isHanded = ProductHandler(state);
                    break;

                case DescriptorRole.Release:
                    isHanded = ReleaseHandler(state);
                    break;

                case DescriptorRole.Artifact:
                    isHanded = ArtifactHandler(state);
                    break;

                case DescriptorRole.Component: 
                    ReleaseComponentHandler(state);
                    break;
            }

            if (!isHanded)
                break;
        }
        return isHanded;
    }

    // ────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    bool NamespaceHandler(AppBuildingState state)
    {
        state.nsKey = NamespaceBuilder.GetKey(state.Desc);
        if (!_library.TryGetNamespace(state.nsKey, out state.ns) && state.isBuildNew)
        {
            state.ns = NamespaceBuilder.Build(state.Desc, out _);
            _library.Append(state.nsKey, state.ns);
        }
        return state.ns is not null;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <exception cref="Exception"></exception>
    bool ProductHandler(AppBuildingState state)
    {
        if (state.ns is null)
            throw new Exception("Обнаружен продукт без пространства имён!");

        state.productKey = ProductBuilder.GetKey(state.Desc, state.ns);
        if (!_library.TryGetApp(state.productKey, out state.product) && state.isBuildNew)
        {
            state.product = ProductBuilder.Build(state.Desc, state.entityType, state.ns);
            _library.Append(state.productKey, state.product);
        }
        return state.product is not null;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <exception cref="Exception"></exception>
    bool ReleaseHandler(AppBuildingState state)
    {
        // Release строим только если DetectionIntent требует
        if (state.product is null || (state.intent > BuildIntent.Component))
            throw new Exception("Обнаружен релиз без инициализированного продукта!");

        state.releaseKey = ReleaseBuilder.GetKey(state.Desc, state.product);
        if (!_library.TryGetRelease(state.releaseKey, out state.release) && state.isBuildNew)
        {
            state.release = ReleaseBuilder.Build(state.Desc, state.product);
            _library.Append(state.releaseKey, state.release);
        }
        return state.release is not null;
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    bool ArtifactHandler(AppBuildingState state)
    {
        if (_library.TryGetArtifact(state.currentPath, out state.artifact))
            return true;

        if (state.intent is BuildIntent.ReleaseArtifact || state.intent is BuildIntent.Component)
        {
            ReleaseArtifactHandler(state);
        }
        else if (state.intent is BuildIntent.ProductArtifact && state.product is not null)
        {
            ProductArtifactHandler(state);
        }
        else if (state.intent is BuildIntent.Orphan)
        {
            NamespaceArtifactHandler(state);
        }
        else
        {
            Debugger.Break();
        }

        if (state.artifact != null)
        {
            state.artifact.Index = _indexer.BuildLazyIndex(state.currentPath);
            _library.Append(state.currentPath, state.artifact);
            return true;
        }
        else
        {
            Debug.WriteLine($"Last Artifact:{state.currentPath}");
            Debugger.Break();
            return false;
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    void ReleaseArtifactHandler(AppBuildingState state)
    {
        state.releaseKey ??= ReleaseBuilder.GetKey(state.Desc, state.product);
        if (!_library.TryGetRelease(state.releaseKey, out state.release) && state.isBuildNew)
        {
            state.release = ReleaseBuilder.Build(state.Desc, state.product);
            _library.Append(state.releaseKey, state.release);
        }
        if(state.release is not null)
        {
            var arch = state.Desc.Arch ?? Config.GetArchitecture();
            state.artifact = ArtifactBuilder.BuildRelease(state.release, state.currentPath, state.artifactType, arch);
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    void ProductArtifactHandler(AppBuildingState state)
    {
        var arch = state.Desc.Arch ?? Config.GetArchitecture();
        state.artifact = ArtifactBuilder.BuildProduct(state.product, state.currentPath, state.artifactType, arch);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    void NamespaceArtifactHandler(AppBuildingState state)
    {
        var arch = state.Desc.Arch ?? Config.GetArchitecture();
        state.artifact = ArtifactBuilder.BuildOrphan(state.ns, state.currentPath, state.artifactType, arch);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="compPath"></param>
    void ReleaseComponentHandler(AppBuildingState state)
    {
        if (state.artifact is null || state.Desc.Name is null)
            Debugger.Break();

        var name = state.Desc.Name ?? Path.GetFileName(state.currentPath);
        var comp = ComponentBuilder.BuildReleaseComp(state.artifact as ReleaseArtifact, name, state.currentPath, state.compEntityType);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="compPath"></param>
    void ProductComponentHandler(AppBuildingState state)
    {
        if (state.product is null)
            Debugger.Break();

        var name = state.Desc.Name ?? Path.GetFileName(state.currentPath);
        var comp = ComponentBuilder.BuildProductComp(state.product, name, state.currentPath, state.compEntityType);
    }

    // ────────────────────────────────────────────────────────────────────────────────────────────────────────────────
}

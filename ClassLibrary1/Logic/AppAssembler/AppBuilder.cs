
using System.Diagnostics;

using CORE.Library;
using CORE.SystemWatcher;
using CORE.Logic.Indexer;
using CORE.Logic.TopologyAnalyzer;
using CORE.Logic.AppAssembler.Helpers;
using CORE.Logic.Detectors.Interfaces;
using CORE.ConfigsAndPolicy.Applications;

namespace CORE.Logic.AppAssembler;

// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
//  AppBuilder
//
//  Потребляет коллекцию DetectionResult и собирает из них дерево:
//  Namespace → Product → Release → ReleaseArtifact → Component
//          |         |
//          |         └→ ProductArtifact (без Release)
//          |
//          └→ NSArtifact (Orphan)
//
//  Состояние хранится внутри AppLibrary — Build() можно вызывать инкрементально.
// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal sealed class AppBuilder
{
    // ── зависимости ──────────────────────────────────────────────────────────

    readonly AppIndexer _indexer;
    readonly AppLibrary _library;
    readonly AppSignatureParsersFactory _parsers = new();

    // ── конструктор ──────────────────────────────────────────────────────────

    internal AppBuilder(AppIndexer indexer, AppLibrary library)
    {
        _indexer = indexer;
        _library = library;

        _parsers.Register(new WindowsAppsParser());
        _parsers.Register(new ScoopParser());
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Build — детектор подтвердил путь
    // ─────────────────────────────────────────────────────────────────────────

    public void Build(IEnumerable<DetectionResult> detections, BuildMode mode)
    {
        foreach (var detection in detections)
        {
            string? nsKey = null, prodKey = null;
            if(detection.Key is not null)
            {
                var keys = detection.Key.Split("::");
                nsKey = keys[0];
                prodKey = keys.ElementAtOrDefault(1);
            }

            var state = new AppBuildingContext()
            {
                mode            = mode,
                intent          = AssemlyIntent.Resolve(detection.Type),
                artifactType    = TypeConversions.ToArtifact(detection.Type),
                entityType      = TypeConversions.ToEntity(detection.Type),
                compEntityType  = TypeConversions.ComponentEntity(detection.Type),
                fullPath        = detection.Evidence.Path,

                nsKey = nsKey,
                productKey = prodKey,
            };

            var chain = _parsers.Parse(detection.Evidence);
            if (!BuildingMachine(state, chain))
                Debugger.Break();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Bonding — пути не прошедшие детектор
    // ─────────────────────────────────────────────────────────────────────────

    public void Bonding(IEnumerable<DirectoryEvidence> paths, out List<DirectoryEvidence> remains)
    {
        remains = [];
        foreach (var dir in paths)
        {
            if (!Bonding(dir))
                remains.Add(dir);
        }
    }

    public bool Bonding(DirectoryEvidence directory)
    {
        var chain = _parsers.Parse(directory);

        // Детерминированный репозиторий → CreateGhost, иначе → AttachOnly
        var mode = _parsers.IsDeterministic(directory)
            ? BuildMode.CreateGhost
            : BuildMode.AttachOnly;

        // Intent определяем структурно из цепочки — TypeDetection недоступен
        var intent = chain.Any(x => x.Role is DescriptorRole.Component) ? BuildIntent.Component :
                     chain.Any(x => x.Role is DescriptorRole.Release) ? BuildIntent.ReleaseArtifact :
                     chain.Any(x => x.Role is DescriptorRole.Product) ? BuildIntent.ProductArtifact :
                     BuildIntent.Orphan;

        var state = new AppBuildingContext()
        {
            mode            = mode,
            intent          = intent,
            artifactType    = TypeArtifact.Unknow,
            entityType      = TypeEntity.Unknow,
            compEntityType  = TypeEntity.Unknow,
            fullPath        = directory.Path,
        };

        return BuildingMachine(state, chain);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  BuildingMachine
    // ─────────────────────────────────────────────────────────────────────────

    bool BuildingMachine(AppBuildingContext state, IReadOnlyList<ArtifactDescriptor> chain)
    {
        foreach (var descriptor in chain)
        {
            state.Desc = descriptor;
            state.currentPath = descriptor.Path ?? state.fullPath;
            state.isEnd = descriptor.Path == state.fullPath;

            var ok = descriptor.Role switch
            {
                DescriptorRole.Namespace    => NamespaceHandler(state),
                DescriptorRole.Product      => ProductHandler(state),
                DescriptorRole.Release      => ReleaseHandler(state),
                DescriptorRole.Artifact     => ArtifactHandler(state),
                DescriptorRole.Component    => ComponentHandler(state),
                _ => throw new NotImplementedException()
            };

            // Только провал Namespace обрывает цепочку — без него некуда деградировать.
            // Product и Release при неудаче молча обнуляют state.product/release,
            // ArtifactHandler затем деградирует до NSArtifact или ProductArtifact.
            if (!ok)
                return false;
        }

        // Успех — удалось создать хотя бы артефакт
        return state.artifact is not null;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Handlers
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Возвращает false только если Namespace не найден И создавать нельзя.
    /// Это единственный случай когда путь уходит в remains.
    /// </summary>
    bool NamespaceHandler(AppBuildingContext state)
    {
        state.nsKey ??= NamespaceBuilder.GetKey(state.Desc);

        if (!_library.TryGetNamespace(state.nsKey, out state.ns))
        {
            if (!state.CanCreate)
                return false;

            state.ns = NamespaceBuilder.Build(state.Desc, out _, isGhost: state.IsGhostMode);
            _library.Append(state.nsKey, state.ns);
        }

        return true;
    }

    /// <summary>
    /// Всегда возвращает true — при отсутствии Product в AttachOnly оставляем state.product=null,
    /// ArtifactHandler деградирует до NSArtifact.
    /// </summary>
    bool ProductHandler(AppBuildingContext state)
    {
        if (state.ns is null)
            throw new InvalidOperationException("Product без Namespace — нарушение инварианта цепочки.");
        
        state.productKey ??= ProductBuilder.GetKey(state.Desc, state.ns);

        if (!_library.TryGetApp(state.productKey, out state.product) && state.CanCreate)
        {
            state.product = ProductBuilder.Build(state.Desc, state.entityType, state.ns, isGhost: state.IsGhostMode);

            _library.Append(state.productKey, state.product);
        }

        // Не обрываем цепочку — деградация происходит в ArtifactHandler
        return true;
    }

    /// <summary>
    /// Всегда возвращает true — при отсутствии Release оставляем state.release=null,
    /// ArtifactHandler деградирует до ProductArtifact.
    /// </summary>
    bool ReleaseHandler(AppBuildingContext state)
    {
        // Без Product Release некуда крепить — пропускаем
        if (state.product is null)
            return true;

        // Убеждаемся что intent требует Release
        if (state.intent is not (BuildIntent.ReleaseArtifact or BuildIntent.Component))
            return true;

        state.releaseKey = ReleaseBuilder.GetKey(state.Desc, state.product);

        if (!_library.TryGetRelease(state.releaseKey, out state.release) && state.CanCreate)
        {
            state.release = ReleaseBuilder.Build(state.Desc, state.product);
            _library.Append(state.releaseKey, state.release);
        }

        // Не обрываем цепочку — деградация происходит в ArtifactHandler
        return true;
    }

    /// <summary>
    /// Определяет куда класть артефакт по фактическому состоянию state (стратегия деградации).
    /// release → ReleaseArtifact
    /// product → ProductArtifact
    /// ns      → NSArtifact
    /// ничего  → false (не должно происходить, NamespaceHandler уже отсёк)
    /// </summary>
    bool ArtifactHandler(AppBuildingContext state)
    {
        // Артефакт уже зарегистрирован — фиксируем в state и идём дальше
        if (_library.TryGetArtifact(state.currentPath, out state.artifact))
            return true;

        var arch = state.Desc.Arch ?? SystemEnvairment.GetArchitecture();

        if (state.release is not null)
        {
            state.artifact = ArtifactBuilder.BuildRelease(
                state.release, state.currentPath, state.artifactType, arch);
        }
        else if (state.product is not null)
        {
            // Release не найден или не создан → деградация до ProductArtifact
            state.artifact = ArtifactBuilder.BuildProduct(
                state.product, state.currentPath, state.artifactType, arch);
        }
        else if (state.ns is not null)
        {
            // Product не найден или не создан → деградация до NSArtifact
            state.artifact = ArtifactBuilder.BuildOrphan(
                state.ns, state.currentPath, state.artifactType, arch);
        }
        else
        {
            // NamespaceHandler уже должен был вернуть false — сюда попасть нельзя
            Debug.Fail($"ArtifactHandler без Namespace: {state.currentPath}");
            return false;
        }

        state.artifact.Index = _indexer.BuildLazyIndex(state.currentPath);
        _library.Append(state.currentPath, state.artifact);
        return true;
    }

    /// <summary>
    /// Компонент крепится к ReleaseArtifact если есть, иначе к Product.
    /// Никогда не обрывает цепочку.
    /// </summary>
    bool ComponentHandler(AppBuildingContext state)
    {
        var name = state.Desc.Name ?? Path.GetFileName(state.currentPath);

        if (state.artifact is ReleaseArtifact releaseArtifact)
        {
            ComponentBuilder.BuildReleaseComp(
                releaseArtifact, name, state.currentPath, state.compEntityType);
        }
        else if (state.product is not null)
        {
            ComponentBuilder.BuildProductComp(
                state.product, name, state.currentPath, state.compEntityType);
        }
        else
        {
            Debug.WriteLine($"Component без владельца пропущен: {state.currentPath}");
        }

        return true;
    }
}
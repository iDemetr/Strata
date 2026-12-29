
using System.Diagnostics;
using System.Runtime.InteropServices;

using CORE.Helpers;
using CORE.Logic.PathTokenizers;
using CORE.Logic.TopologyAnalyzer;
using CORE.Logic.Detectors.Interfaces;

namespace CORE.Logic.AppAssembler.Helpers;

// ─────────────────────────────────────────────────────────────────────────────
//  Интерфейс: парсер пути → цепочка дескрипторов
// ─────────────────────────────────────────────────────────────────────────────

internal interface IAppSignatureParser
{
    bool CanParse(DirectoryEvidence dir);

    /// <summary>
    /// Возвращает true если парсер работает с детерминированным форматом пути
    /// (WindowsApps, Scoop и т.д.) — т.е. структура пути однозначно задаёт иерархию.
    /// Используется Bonding для выбора BuildMode.CreateGhost.
    /// </summary>
    bool IsDeterministic(DirectoryEvidence evidence);

    /// <summary>
    /// Возвращает упорядоченную цепочку дескрипторов:
    /// Namespace → Product → (Release →) Artifact → (Component →)
    /// </summary>
    IReadOnlyList<ArtifactDescriptor> Parse(DirectoryEvidence dir);
}

// ─────────────────────────────────────────────────────────────────────────────
//  Фабрика парсеров
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class AppSignatureParsersFactory
{
    readonly List<IAppSignatureParser> Parsers = new();

    public void Register(IAppSignatureParser parser) => Parsers.Add(parser);

    /// <summary>
    /// Возвращает true если путь будет обработан детерминированным парсером.
    /// </summary>
    public bool IsDeterministic(DirectoryEvidence evidence)
    {
        foreach (var p in Parsers)
            if (p.CanParse(evidence))
                return p.IsDeterministic(evidence);

        return DefaultParser.Instance.IsDeterministic(evidence);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="dir"></param>
    /// <returns></returns>
    public IReadOnlyList<ArtifactDescriptor> Parse(DirectoryEvidence dir)
    {
        foreach (var p in Parsers)
            if (p.CanParse(dir))
                return p.Parse(dir);

        return DefaultParser.Instance.Parse(dir);
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  WindowsApps parser
//  Путь: C:\...\WindowsApps\Microsoft.MicrosoftEdge.Stable_139.0.3405.102_neutral__8wekyb3d8bbwe
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class WindowsAppsParser : IAppSignatureParser
{
    public bool CanParse(DirectoryEvidence dir) => dir.Path.Contains(@"\WindowsApps\"); // TODO: вынести в конфиги

    public bool IsDeterministic(DirectoryEvidence evidence) => true;

    public IReadOnlyList<ArtifactDescriptor> Parse(DirectoryEvidence dir)
    {
        var chain = new List<ArtifactDescriptor>();
        var tokens = WindowasAppTokenizer.Tokenize(dir.Name, 0);

        if (tokens is null)
            return chain;

        string? nsName = null;
        string? prodName = null;
        //string? compName = null;

        Version? releaseVersion = null;
        string? releaseChannel = null;
        Architecture? releaseArch = null;
        
        // Атомы [Vendor, Product, Version, Channel] из одного сегмента
        foreach (var atom in tokens)
        {
            if(atom.Kind == AtomKind.Name)
            {
                if (nsName is null) nsName = atom.Normal;
                else if (prodName is null) prodName = atom.Normal;
                //else if (compName is null) compName = atom.Normal;
                else throw new ArgumentException();
            }
            else if (atom.Kind == AtomKind.Channel)
            {
                releaseChannel = atom.Normal;
            }
            else if (atom.Kind == AtomKind.Version)
            {
                releaseVersion = atom.Version;
            }
            else if (atom.Kind == AtomKind.Arch)
            {
                releaseArch = atom.Arch;
            }
        }

        if (nsName is null)
            return chain;

        prodName ??= nsName;

        //if(segments.Length > 1) { Debugger.Break(); }

        // ── Топология WindowsApps
        chain.Add(ArtifactDescriptorFabric.Ns(nsName));
        chain.Add(ArtifactDescriptorFabric.Product(prodName.Replace("Microsoft", ""))); // TODO: вынести в конфиги

        if (releaseChannel != null || releaseVersion != null)
        {
            chain.Add(ArtifactDescriptorFabric.Release(releaseVersion, releaseChannel));
        }
        else Debugger.Break();

        chain.Add(ArtifactDescriptorFabric.Artifact(dir.Path, releaseArch));   

        return chain;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Scoop parser
//  Путь: <scoop_root>\apps\<product>\<version>\...
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class ScoopParser : IAppSignatureParser
{
    public bool CanParse(DirectoryEvidence dir) => dir.Root.Contains(@"\Scoop\"); // TODO: вынести в конфиги

    public bool IsDeterministic(DirectoryEvidence evidence) => true;

    public IReadOnlyList<ArtifactDescriptor> Parse(DirectoryEvidence dir)
    {
        var parts = Tokenizer.SplitPath(dir.RelativePath);
        // parts[0] = "apps", parts[1] = product, parts[2] = version
        if (parts.Length < 3 || !Version.TryParse(parts[2], out var version))
            return DefaultParser.Instance.Parse(dir);

        var product = Tokenizer.NormalizeName(parts[1]);
        return
        [
            ArtifactDescriptorFabric.Ns(product),
            ArtifactDescriptorFabric.Product(product),
            ArtifactDescriptorFabric.Release(version, string.Empty),
            ArtifactDescriptorFabric.Artifact(dir.Path, Architecture.X64)
        ];
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Default parser — делегирует PathTopology
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class DefaultParser : IAppSignatureParser
{
    public static DefaultParser Instance { get; } = new();

    public bool CanParse(DirectoryEvidence dir) => true;

    public bool IsDeterministic(DirectoryEvidence evidence) => false;

    public IReadOnlyList<ArtifactDescriptor> Parse(DirectoryEvidence dir)
        => PathTopology.Analyze(dir.RelativePath, dir.Path);
}
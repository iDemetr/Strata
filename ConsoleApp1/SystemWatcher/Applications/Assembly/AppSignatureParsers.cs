
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.TopologyAnalyzer;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

// ─────────────────────────────────────────────────────────────────────────────
//  Интерфейс: парсер пути → цепочка дескрипторов
// ─────────────────────────────────────────────────────────────────────────────

internal interface IAppSignatureParser
{
    bool CanParse(DetectionResult detection);

    /// <summary>
    /// Возвращает упорядоченную цепочку дескрипторов:
    /// Namespace → Product → (Release →) Artifact → (Component →)
    /// </summary>
    IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult detection);
}

// ─────────────────────────────────────────────────────────────────────────────
//  Фабрика парсеров
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class AppSignatureParsersFactory
{
    readonly List<IAppSignatureParser> Parsers = new();

    public void Register(IAppSignatureParser parser) => Parsers.Add(parser);

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult detection)
    {
        foreach (var p in Parsers)
            if (p.CanParse(detection))
                return p.Parse(detection);

        return DefaultParser.Instance.Parse(detection);
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  WindowsApps parser
//  Путь: C:\...\WindowsApps\Microsoft.MicrosoftEdge.Stable_139.0.3405.102_neutral__8wekyb3d8bbwe
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class WindowsAppsParser : IAppSignatureParser
{
    public bool CanParse(DetectionResult d) => d.EntityId == "WindowsStoreApp";

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult d)
    {
        var chain = new List<ArtifactDescriptor>();
        var name = Path.GetFileName(d.Evidence.Path);
        //var segments = Tokenizer.SplitPath(d.Evidence.RelativePath);

        var tokens = WindowasAppTokenizer.Tokenize(name, 0);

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

        if (prodName is null)
            prodName = nsName;

        //if(segments.Length > 1) { Debugger.Break(); }

        // ── Топология WindowsApps
        chain.Add(ArtifactDescriptorFabric.Ns(nsName));
        chain.Add(ArtifactDescriptorFabric.Product(prodName));

        if (releaseChannel != null || releaseVersion != null)
        {
            chain.Add(ArtifactDescriptorFabric.Release(releaseVersion, releaseChannel));
        }
        else Debugger.Break();

        chain.Add(ArtifactDescriptorFabric.Artifact(d.Evidence.Path, releaseArch));   

        return chain;
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Scoop parser
//  Путь: <scoop_root>\apps\<product>\<version>\...
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class ScoopParser : IAppSignatureParser
{
    public bool CanParse(DetectionResult d) => d.EntityId == "Scoop";

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult d)
    {
        var parts = Tokenizer.SplitPath(d.Evidence.RelativePath);
        // parts[0] = "apps", parts[1] = product, parts[2] = version
        if (parts.Length < 3 || !Version.TryParse(parts[2], out var version))
            return DefaultParser.Instance.Parse(d);

        var product = Tokenizer.NormalizeName(parts[1]);
        return
        [
            ArtifactDescriptorFabric.Ns(product),
            ArtifactDescriptorFabric.Product(product),
            ArtifactDescriptorFabric.Release(version, string.Empty),
            ArtifactDescriptorFabric.Artifact(d.Evidence.Path, Architecture.X64)
        ];
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Default parser — делегирует PathTopology
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class DefaultParser : IAppSignatureParser
{
    public static DefaultParser Instance { get; } = new();

    public bool CanParse(DetectionResult d) => true;

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult d)
        => PathTopology.Analyze(d.Evidence.RelativePath, d.Evidence.Path);
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  Роль дескриптора в иерархии сборки
// ─────────────────────────────────────────────────────────────────────────────

internal enum DescriptorRole
{
    Namespace,
    Product,
    Release,
    Artifact,
    Component
}

// ─────────────────────────────────────────────────────────────────────────────
//  Плоский дескриптор — результат разбора одного пути парсером
// ─────────────────────────────────────────────────────────────────────────────

internal record ArtifactDescriptor
{
    public required DescriptorRole Role { get; init; }

    /// <summary>Имя: для Namespace / Product / Component</summary>
    public string? Name { get; init; }

    /// <summary>Физический путь: для Artifact / Component</summary>
    public string? Path { get; init; }

    public Version? Version { get; init; }
    public string? Channel { get; init; }
    public Architecture? Arch { get; init; }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Интерфейс: парсер пути → цепочка дескрипторов
// ─────────────────────────────────────────────────────────────────────────────

internal interface IArtifactLayoutParser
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

internal sealed class ArtifactParserFactory
{
    readonly List<IArtifactLayoutParser> Parsers = new();

    public void Register(IArtifactLayoutParser parser) => Parsers.Add(parser);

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

internal sealed class WindowsAppsParser : IArtifactLayoutParser
{
    // Vendor.Product_Version_Channel__hash
    static readonly Regex Rx = new(
        @"^([^.]+)\.([^_]+)_(\d+(?:\.\d+)*)_([^_]*)__\S+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public bool CanParse(DetectionResult d) => d.EntityId == "WindowsApps";

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult d)
    {
        var name = Path.GetFileName(d.Evidence.Path);
        var m = Rx.Match(name);

        if (!m.Success)
            return DefaultParser.Instance.Parse(d);

        Version.TryParse(m.Groups[3].Value, out var version);

        return
        [
            new() { Role = DescriptorRole.Namespace, Name = m.Groups[1].Value },
            new() { Role = DescriptorRole.Product,   Name = m.Groups[2].Value },
            new() { Role = DescriptorRole.Release,
                    Version = version,
                    Channel = m.Groups[4].Value },
            new() { Role = DescriptorRole.Artifact,  Path = d.Evidence.Path }
        ];
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Scoop parser
//  Путь: <scoop_root>\apps\<product>\<version>\...
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class ScoopParser : IArtifactLayoutParser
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
            new() { Role = DescriptorRole.Namespace, Name = product },
            new() { Role = DescriptorRole.Product,   Name = product },
            new() { Role = DescriptorRole.Release,   Version = version, Channel = string.Empty },
            new() { Role = DescriptorRole.Artifact,  Path = d.Evidence.Path }
        ];
    }
}

// ─────────────────────────────────────────────────────────────────────────────
//  Default parser — делегирует PathTopology
// ─────────────────────────────────────────────────────────────────────────────

internal sealed class DefaultParser : IArtifactLayoutParser
{
    public static readonly DefaultParser Instance = new();

    public bool CanParse(DetectionResult d) => true;

    public IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult d)
        => PathTopology.Analyze(d.Evidence.RelativePath, d.Evidence.Path);
}
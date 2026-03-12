
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

// --------------------------------------------------------------------------------------------------------------------

/// <summary>
/// Роль дескриптора в иерархии
/// </summary>
enum TypeDescriptor
{
    Namespace,   // группирующий домен (AMD, Microsoft, Java)
    Product,     // логический продукт (Visual Studio, jre, Edge)
    Release,     // конкретный выпуск — версия + канал
    Artifact,    // физический путь установки
    Component    // подпрограмма/SDK внутри артифакта
}

internal record ArtifactDescriptor(string path,string name, TypeDescriptor type)
{
    public TypeDescriptor Type = type;
    public string? Name = name;         // для Namespace / Product / Component
    public string? Path = path;         // для Artifact / Component
    public Version? Version;            // для Release / Component
    public string? Channel;             // для Release / Component
    public Architecture? Arch;          // для Artifact / Release
}

internal interface IArtifactLayoutParser
{
    bool CanParse(DetectionResult detection);

    IReadOnlyList<ArtifactDescriptor> Parse(DetectionResult detection);
}

internal sealed class ArtifactParserFactory
{
    List<IArtifactLayoutParser> Parsers { get; } = new();
    DefaultParser DefaultParser = new();

    public void Register(IArtifactLayoutParser parser)
        => Parsers.Add(parser);

    public ArtifactDescriptor Parse(DetectionResult detection)
    {
        foreach (var p in Parsers)
            if (p.CanParse(detection))
                return p.Parse(detection);

        return DefaultParser.Parse(detection);
    }
}

// --------------------------------------------------------------------------------------------------------------------

class WindowsAppsParser : IArtifactLayoutParser
{
    internal static Regex NameRegx = new(@"\.([^\\_]+?)(?=_\d+(?:\.\d+)+_)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex DomenRegx = new(@"\\([^\\]+?)\.", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex BranchRegx = new(@"\.([^_]+)(?=_\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex VersionRegx = new(@"(\d+(?:\.\d+)*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static Regex rx = new(@"([^\.]+)\.([^_]+)_([^_]+)_(\d+(?:\.\d+)*)_([^_]+)");

    public bool CanParse(DetectionResult d)
        => d.EntityId == "WindowsApps";

    public ArtifactDescriptor Parse(DetectionResult d)
    {
        var name = Path.GetFileName(d.Evidence.Path);

        var m = rx.Match(name);

        return new ArtifactDescriptor(d.Evidence.Path)
        {
            Namespace = m.Groups[1].Value,
            Product = m.Groups[2].Value,
            Channel = m.Groups[3].Value,
            Version = Version.Parse(m.Groups[4].Value),
            //Architecture = Architecture.X64            
        };
    }
}

class ScoopParser : IArtifactLayoutParser
{
    public bool CanParse(DetectionResult d)
        => d.EntityId == "Scoop";

    public ArtifactDescriptor Parse(DetectionResult d)
    {
        var parts = Tokenizer.SplitPath(d.Evidence.RelativePath);

        return new ArtifactDescriptor(d.Evidence.Path)
        {
            Product = parts[1],
            Version = Version.Parse(parts[2])
        };
    }
}

class DefaultParser : IArtifactLayoutParser
{
    public bool CanParse(DetectionResult d)
        => true;

    public ArtifactDescriptor Parse(DetectionResult d)
    {
        return ParseInstallDir(d.Evidence.RelativePath);
    }

    internal ArtifactDescriptor ParseInstallDir(string path)
    {
        var segments = Tokenizer.SplitPath(path);

        string? vendor = null;
        string? product = null;
        string? component = null;
        Version? version = null;
        string? channel = null;

        for (int i = segments.Length - 1; i >= 0; i--)
        {
            var s = PathSegment.Classify(segments[i]);
            var tail = s.Substring;

            switch (s.Type)
            {
                case SegmentType.Vendor:
                    vendor = s.Normalized;
                    break;
                case SegmentType.Product:
                    product = s.Normalized;
                    break;
                case SegmentType.Component:
                    component = s.Normalized;
                    break;
                case SegmentType.Version:
                    version = s.Version;
                    break;
                case SegmentType.Channel:
                    channel = s.Normalized;
                    break;
                case SegmentType.Unknown:                    
                default:
                    break;
            }

            if (!string.IsNullOrEmpty(tail))
            {

            }
        }

        return new ArtifactDescriptor(path)
        {
            Vendor = vendor,
            Product = product,
            Component = component,
            Version = version,
            Channel = channel
        };
    }

}

// --------------------------------------------------------------------------------------------------------------------

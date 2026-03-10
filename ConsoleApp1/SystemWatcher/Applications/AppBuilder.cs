
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

class InstallArtifact
{
    public string Path;

    public string? Vendor;
    public string? Product;

    public Version? Version;
    public string? Channel;

    public Architecture? Architecture;
}

internal sealed class AppBuilder
{
    AppIndexer Indexer { get; set; }
    AppLibrary AppLibrary { get; init; }

    const double Threshold = 0.45;

    internal AppBuilder(AppLibrary library, AppIndexer indexer)
    {
        AppLibrary = library;
        Indexer = indexer;
    }

    public void Build(IEnumerable<DetectionResult> detections)
    {
        var domains = NamespaceBuilder.Build(detections);
        var result = new List<Product>();

        foreach (var (@namespace, childrens) in domains)
        {
            Dictionary<string, Product> products = new();
            foreach (var item in childrens)
            {
                var productId = ProductBuilder.GetProductID(item);
                if (!products.TryGetValue(productId, out var prod))
                {
                    prod = ProductBuilder.Build(item, @namespace);
                }

                var (channel, version) = ReleaseBuilder.Get(item);
                Release? release = prod.Releases.Find(x => x.Channel == channel && x.Version == version);
                if (release is null)
                {
                    release = ReleaseBuilder.Build(item, prod);
                }

                var pathArtifact = ArtifactBuilder.Get(item);
                Artifact? artifact = release.Artifacts.Find(x=>x.Path == pathArtifact);
                if(artifact is null)
                {
                    artifact = ArtifactBuilder.Build(item, release);
                    var index = Indexer.BuildLazyIndex(item.Evidence.Path);
                    artifact.Index = index;
                }

                var componentName = ComponentBuilder.Get(item);
                if (componentName is not null)
                    ComponentBuilder.Build(item, artifact);
            }
        }
    }
}

internal static class NamespaceBuilder
{
    static string GetPartPath(string path, int index)
    {
        var parts = Tokenizer.SplitPath(path);
        return parts.Length > index ? (string)parts.GetValue(index) : "";
    }

    static string NormalizeName(string name)
    {
        //name = name.Replace("Microsoft", "");
        name = Regex.Replace(name, @"\d+(\.\d+)+", "");
        return name.Trim();
    }

    internal static List<(Namespace, List<DetectionResult>)> Build(IEnumerable<DetectionResult> dirs)
    {
        //Dictionary<Namespace, List<DetectionResult>> res = new();
        //Dictionary<string, Namespace> nmspces = new();

        //foreach (var item in dirs)
        //{
        //    var key = NormilizeName(GetPartPath(item.Evidence.RelativePath, 0));
        //    if (nmspces.ContainsKey(key))
        //    {
        //        res[nmspces[key]].Add(item);
        //    }
        //    else
        //    {
        //        var nmspc = new Namespace() { Id = key };
        //        nmspces.Add(key, nmspc);
        //        res.Add(nmspc, new() { item });
        //    }
        //}
        //return res.Select(g=> (g.Key, g.Value)).ToList();

        return dirs
            .GroupBy(x => NormalizeName(GetPartPath(x.Evidence.RelativePath, 0)), StringComparer.OrdinalIgnoreCase)
            .Select(g => (new Namespace { Id = g.Key }, g.ToList()))
            .ToList();
    }
}

internal static class ProductBuilder
{
    static string NormalizeName(string name)
    {
        name = Regex.Replace(name, @"\d+(\.\d+)+", "");
        return name.Trim();
    }

    internal static Product Build(DetectionResult detection, Namespace @namespace)
    {
        var name = GetProductID(detection);
        var prod = new Product(@namespace, name);
        prod.Fingerprint.Add(name);

        @namespace.Products.Add(prod);
        @namespace.Fingerprint.Add(name);

        return prod;
    }

    internal static string GetProductID(DetectionResult detection)
    {
        if (detection.EntityId == "WindowsApps")
        {
            var match = WindowsAppsParser.NameRegx.Match(detection.Evidence.Name);
            if (match.Success)
                return match.Value;
            else
                throw new FormatException();
        }
        else
        {
            return NormalizeName(detection.Evidence.RelativePath);
        }
    }
}

internal static class ReleaseBuilder
{
    internal static Release Build(DetectionResult detection, Product prod)
    {
        var (channel, vers) = Get(detection);
        var rel = new Release(channel, vers, prod);

        prod.Releases.Add(rel);

        return rel;
    }

    internal static (string, Version) Get(DetectionResult detection)
    {
        var prodPath = detection.Evidence.RelativePath;
        var vers = Version.Parse(prodPath);

        string channel = "";
        if (DetectionRules.DetectorBranch.Math(prodPath, out var matches))
        {
            channel = matches[0].Value;
        }

        return (channel, vers);
    }
}

internal static class ArtifactBuilder
{
    internal static Artifact Build(DetectionResult detection, Release release)
    {
        var pathArtifact = Get(detection);
        var artifact = new Artifact(release, detection.Evidence.Path, (TypeEntity)detection.Type) { 
            //Arch = 
        };

        release.Artifacts.Add(artifact);

        return artifact;
    }

    internal static string Get(DetectionResult detection)
    {
        if(detection.EntityId=="WindowsApps")
        {
            return detection.Evidence.Path;
        }
        else
        {
            return detection.Evidence.Path; // TODO: доработать
        }
    }
}

internal static class ComponentBuilder
{
    internal static Component Build(DetectionResult detection, Artifact artifact)
    {
        var name = Get(detection);
        var component = new Component(artifact, name, detection.Evidence.Path, TypeEntity.Application);

        artifact.Components.Add(component);
        artifact.Release.Product.Fingerprint.Add(name);

        return component;
    }

    internal static string Get(DetectionResult detection)
    {
        if (detection.EntityId == "WindowsApps")
        {
            return detection.Evidence.Name;
        }
        else
        {
            return detection.Evidence.Name; // TODO: доработать
        }
    }
}

public static class Similarity
{
    public static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        int intersection = a.Intersect(b).Count();
        int union = a.Union(b).Count();

        if (union == 0)
            return 0;

        return (double)intersection / union;
    }
}

internal static class WindowsAppsParser
{
    internal static Regex NameRegx = new(@"\.([^\\_]+?)(?=_\d+(?:\.\d+)+_)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex DomenRegx = new(@"\\([^\\]+?)\.", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex BranchRegx = new(@"\.([^_]+)(?=_\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    internal static Regex VersionRegx = new(@"(\d+(?:\.\d+)*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
}

internal sealed class AppParser
{
    InstallArtifact ParseInstallDir(string path)
    {
        var segments = Tokenizer.SplitPath(path);

        string? vendor = null;
        string? product = null;
        Version? version = null;
        string? channel = null;

        for (int i = segments.Length - 1; i >= 0; i--)
        {
            var s = segments[i];

            if (version == null && Version.TryParse(s, out var vers))
            {
                version = vers;
                continue;
            }

            if (channel == null && DetectionRules.DetectorBranch.Math(s, out var matches))
            {
                channel = matches.Last().Value;
                continue;
            }

            if (product == null)
            {
                product = s;
                continue;
            }

            if (vendor == null)
            {
                vendor = s;
                break;
            }
        }

        return new InstallArtifact
        {
            Vendor = vendor,
            Product = product,
            Version = version,
            Channel = channel,
            Path = path
        };
    }
}

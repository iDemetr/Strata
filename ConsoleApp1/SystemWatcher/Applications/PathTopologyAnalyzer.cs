using ConsoleApp1.SystemWatcher.Detectors;

namespace ConsoleApp1.SystemWatcher.Applications;

// --------------------------------------------------------------------------------------------------------------------

enum SegmentType
{
    Unknown,
    Vendor,
    Product,
    Component,
    Version,
    Channel,
    Arch
}

struct PathSegment
{
    public string Normalized;
    public string Substring;

    public SegmentType Type;

    public Version? Version;
}

// --------------------------------------------------------------------------------------------------------------------

/// <summary>
/// 
/// </summary>
internal static class PathTopologyAnalyzer
{
    public static IReadOnlyList<ArtifactDescriptor> Analyze(string relativePath, string fullPath)
    {
        var segments = Tokenizer.SplitPath(relativePath);
        var classified = segments.Select(ClassifySegment).ToArray();

        return BuildDescriptor(classified, segments, fullPath);
    }

    static PathSegment ClassifySegment(string seg)
    {
        // 1. Версия — наивысший приоритет
        if (Version.TryParse(seg, out var v))
            return (SegmentType.Version, seg, v);

        if (Tokenizer.TryGetVersion(seg, out var vs))
            return (SegmentType.Version, vs, Version.Parse(vs));

        // 2. Arch
        if (seg.Equals("x64", StringComparison.OrdinalIgnoreCase) ||
            seg.Equals("x86", StringComparison.OrdinalIgnoreCase))
            return (SegmentType.Arch, seg.ToLower(), null);

        // 3. Известный вендор
        if (KnownVendors.Contains(seg))
            return (SegmentType.Vendor, seg, null);

        // 4. Известный компонент/суффикс
        if (KnownComponents.Contains(seg))
            return (SegmentType.Component, seg, null);

        // 5. Channel/Branch
        if (DetectionRules.DetectorBranch.Match(seg, out var matches))
            return (SegmentType.Channel, matches[0].Value, null);

        return (SegmentType.Unknown, Tokenizer.NormalizeName(seg), null);
    }

    static ArtifactDescriptor BuildDescriptor(
        (SegmentType role, string normalized, Version? version)[] classified,
        string[] segments, string fullPath)
    {
        var desc = new ArtifactDescriptor(fullPath);

        // Собираем индексы по ролям
        var vendorIdx = Array.FindIndex(classified, c => c.role == SegmentType.Vendor);
        var versionIdxs = classified
            .Select((c, i) => (c, i))
            .Where(x => x.c.role == SegmentType.Version)
            .Select(x => x.i).ToList();
        var componentIdx = Array.FindLastIndex(classified, c => c.role == SegmentType.Component);

        int n = classified.Length;

        // Топология: только один сегмент → flat product
        if (n == 1)
        {
            desc.Product = classified[0].normalized;
            return desc;
        }

        // Вендор присутствует
        if (vendorIdx >= 0)
        {
            desc.Vendor = classified[vendorIdx].normalized;

            // Следующий после вендора — продукт (если не версия)
            int prodIdx = vendorIdx + 1;
            if (prodIdx < n && classified[prodIdx].role != SegmentType.Version)
            {
                desc.Product = classified[prodIdx].normalized;

                // Следующий — компонент или версия
                int nextIdx = prodIdx + 1;
                if (nextIdx < n)
                {
                    if (classified[nextIdx].role == SegmentType.Version)
                        desc.Version = classified[nextIdx].version;
                    else if (classified[nextIdx].role == SegmentType.Component
                          || classified[nextIdx].role == SegmentType.Unknown)
                        desc.Component = classified[nextIdx].normalized;
                }
            }
            else if (prodIdx < n && classified[prodIdx].role == SegmentType.Version)
            {
                // Vendor/Version/Component — паттерн SQL Server
                desc.Version = classified[prodIdx].version;
                if (prodIdx + 1 < n)
                    desc.Component = classified[prodIdx + 1].normalized;
            }
        }
        else
        {
            // Нет явного вендора: первый неверсионный — продукт
            int prodIdx = Array.FindIndex(classified, c =>
                c.role == SegmentType.Unknown || c.role == SegmentType.Product);

            if (prodIdx >= 0)
                desc.Product = classified[prodIdx].normalized;

            // Ищем версию
            if (versionIdxs.Count > 0)
                desc.Version = classified[versionIdxs[0]].version;

            // Компонент — последний Unknown после продукта
            if (componentIdx > prodIdx)
                desc.Component = classified[componentIdx].normalized;
        }

        return desc;
    }
}

// --------------------------------------------------------------------------------------------------------------------

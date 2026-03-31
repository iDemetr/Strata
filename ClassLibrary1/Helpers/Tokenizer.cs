
using System.Text.RegularExpressions;

namespace CORE.Helpers;

internal static class Tokenizer
{
    /// <summary>
    /// Сложный паттерн для захвата окружения версии(мареков)
    /// </summary>
    static readonly string VersionEnv = 
        "(?:" +
            "^"     + "|" +     // Или версия с начала строки
            "[-._]" + "|" +     // Или разделители

            // Также маркером может служить v|ver|version|build,
            // которое может стоят посреди или в начале строки, включая разделители
            @"(?:^|[-._\s])(?:v|ver|version|build)[-._\s]*" + 
        ")";

    /// <summary>
    /// Опции на компиляцию и игнорирование капса
    /// </summary>
    static readonly RegexOptions RXOptionsCIC = RegexOptions.Compiled | RegexOptions.IgnoreCase;

    /// <summary>
    /// Детектор версии в классическом виде - 0.1.2.3.4 в произвольном месте строки
    /// </summary>
    static readonly Regex VersionRegex          = new(@$"{VersionEnv}*(\d+(?:[._]\d+)+\b)", RXOptionsCIC);
    /// <summary>
    /// Детектор мажорной версии, только если указана в конце строки
    /// </summary>
    static readonly Regex SingleVersionRegex    = new(@$"{VersionEnv}(\d+$)", RXOptionsCIC);

    /// <summary>
    /// 
    /// </summary>
    static readonly Regex SplitRegex = new(@"[.\-_=]+|(?<=\w)(?=\d)|(?<=\d)(?=\w)", RXOptionsCIC);

    internal static string[] Tokenize(string str)
    {
        str = StringNormalizationExtensions.Normalize(str);
        return SplitRegex.Split(str).Where(x => x.Length > 2).ToHashSet().ToArray();
    }

    internal static string[] TokenizeSpeed(string str)
    {
        str = StringNormalizationExtensions.Normalize(str);
        var res = str.Split([' ', '_', '.', '-', '='], StringSplitOptions.TrimEntries);
        return res;
    }

    internal static string NormalizeName(string name)
    {
        name = Regex.Replace(name, @"\d+(\.\d+)+", "");        
        name = name.Replace("-", " ").Replace("_", " ");
        return name.Trim();
    }

    /// <summary>
    /// Убирает разделители [-_. ] и приводит к нижнему регистру.
    /// "NVIDIA Corporation" → "nvidiacorporation"
    /// "EpicGamesLauncher"  → "epicgameslauncher"
    /// "Epic Games"         → "epicgames"
    /// </summary>
    internal static string Normalize(string s)
        => s.Replace("-", "")
             .Replace("_", "")
             .Replace(".", "")
             .Replace("`", "")
             .Replace("'", "")
             .Replace(" ", "")
             .ToLowerInvariant();

    internal static string[] SplitPath(string path)
    {
        return path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
    }

    internal static string GetPartPath(string path, int index)
    {
        var parts = SplitPath(path);
        return parts.Length > index ? (string)parts.GetValue(index) : "";
    }

    internal static Version ToVersion(string str)
    {
        var parts = str.Split('.');
        if (parts.Length == 1)
            return new Version(int.Parse(str), 0);
        if(parts.Length > 4)
            str = string.Join(".", parts[..4]);

        return new Version(str);
    }

    internal static bool TryGetVersion(string str, out string version, out string raw)
    {
        //str = StringNormalizationExtensions.Normalize(str);
        var match = VersionRegex.Match(str);
        if (!match.Success)
            match = SingleVersionRegex.Match(str);

        //if (match.Success)
        //    Debugger.Break();

        raw = match.Groups[0].Value;
        version = match.Groups[1].Success
        ? match.Groups[1].Value
        : match.Groups[0].Value;

        return match.Success && version != "64" && version != "86";
    }

    internal static string? ExtractVersion(IEnumerable<string> entries)
    {
        foreach (var e in entries)
        {
            var match = VersionRegex.Match(e);
            if (match.Success)
                return match.Value;
        }
        return null;
    }

}

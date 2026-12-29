using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Strata.Core.Tests;

// Fictional files only. Reject every reparse point, including ancestors of the
// repository, before using a path. Never recursively delete a directory.
internal sealed class ConfinedFixture : IDisposable
{
    private readonly HashSet<string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> directories = new(StringComparer.OrdinalIgnoreCase);
    public string Root { get; }

    public ConfinedFixture()
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "AGENTS.md")))
            repo = repo.Parent;
        if (repo == null) throw new IOException("Repository root not found.");
        var reports = Path.Combine(repo.FullName, "docs", "reports");
        VerifyPlainPath(reports);
        Directory.CreateDirectory(reports);
        VerifyPlainPath(reports);
        Root = Path.Combine(reports, "fixture-" + Guid.NewGuid().ToString("N"));
        VerifyPlainPath(Root);
        if (Directory.Exists(Root) || File.Exists(Root)) throw new IOException("Fixture already exists.");
        Directory.CreateDirectory(Root);
        VerifyPlainPath(Root);
        directories.Add(Root);
    }

    // Missing suffixes are allowed for creation. Existing components must be
    // ordinary files/directories. Resolve a link only to diagnose its boundary,
    // and reject it even when its destination is inside the fixture.
    private static void VerifyPlainPath(string path)
    {
        var full = Path.GetFullPath(path);
        var volume = Path.GetPathRoot(full) ?? throw new IOException("No volume.");
        var current = volume;
        foreach (var part in full[volume.Length..].Split(Path.DirectorySeparatorChar,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) == 0) continue;
            FileSystemInfo item = (attributes & FileAttributes.Directory) != 0
                ? new DirectoryInfo(current) : new FileInfo(current);
            var target = item.ResolveLinkTarget(true);
            throw new IOException($"Fixture path contains a reparse point (resolved: {target?.FullName ?? "unknown"}).");
        }
    }

    public string PathFor(string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Split(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar).Any(p => p is "." or ".." or ""))
            throw new IOException("Invalid fixture path.");
        var full = Path.GetFullPath(Path.Combine(Root, relative));
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Path escaped fixture.");
        VerifyPlainPath(full);
        return full;
    }

    public string DirectoryAt(string relative)
    {
        var path = PathFor(relative);
        if (Directory.Exists(path)) throw new IOException("Fixture directory already exists.");
        var parent = Path.GetDirectoryName(path)!;
        if (!directories.Contains(parent)) throw new IOException("Create fixture parent first.");
        Directory.CreateDirectory(path);
        VerifyPlainPath(path);
        directories.Add(path);
        return path;
    }

    public string FileAt(string relative)
    {
        var path = PathFor(relative);
        if (!directories.Contains(Path.GetDirectoryName(path)!))
            throw new IOException("Fixture parent not registered.");
        files.Add(path);
        return path;
    }

    public void Write(string relative, byte[] bytes)
    {
        var path = FileAt(relative);
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.Write(bytes);
        VerifyPlainPath(path);
    }

    public string MoveDirectory(string source, string destination)
    {
        var from = PathFor(source);
        var to = PathFor(destination);
        if (!directories.Contains(from) || directories.Any(d => d.StartsWith(from + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) || !directories.Contains(Path.GetDirectoryName(to)!))
            throw new IOException("Only registered leaf directories can be moved.");
        Directory.Move(from, to);
        VerifyPlainPath(to);
        directories.Remove(from);
        directories.Add(to);
        foreach (var file in files.Where(f => Path.GetDirectoryName(f) == from).ToArray())
        {
            files.Remove(file);
            files.Add(Path.Combine(to, Path.GetFileName(file)));
        }
        return to;
    }

    public void Dispose()
    {
        foreach (var file in files)
        {
            VerifyPlainPath(file);
            if (File.Exists(file)) File.Delete(file);
        }
        foreach (var dir in directories.OrderByDescending(d => d.Length))
        {
            VerifyPlainPath(dir);
            if (Directory.Exists(dir)) Directory.Delete(dir, false);
        }
    }
}

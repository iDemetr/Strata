using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Helpers;

namespace CORE.Library;

/// <summary>A user entry for one copy. DetectedName is retained when the display name changes.</summary>
public sealed record CatalogEntry(Guid Id, string Path, string Executable, string Sha256,
    string DetectedName, string? DisplayName, string? Category, string[] Tags, bool Favorite, bool Hidden)
{
    public CatalogFolder[] Folders { get; init; } = [];
    public string[] Exclusions { get; init; } = [];
    public CatalogTarget[] Targets { get; init; } = [];
    public Guid? ProductId { get; init; }
    public string? UserVersion { get; init; }
    public CatalogAlias[] Aliases { get; init; } = [];
}

public sealed record CatalogFolder(string Path, string Role);
public sealed record CatalogTarget(string Executable, string Sha256);

public sealed record CatalogEdit(string? DisplayName = null, string? Category = null, string[]? Tags = null,
    bool? Favorite = null, bool ToggleFavorite = false, bool? Hidden = null, string? Executable = null);

public enum CatalogStatus { Available, Missing, Changed, Unavailable }

public static partial class CatalogStore
{
    internal sealed record Document(int Version, CatalogEntry[] Entries)
    {
        public ProductCard[] Products { get; init; } = [];
    }
    private const int Version = 1;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static void Initialize(string path)
    {
        path = Path.GetFullPath(path);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, new Document(Version, []), Json);
        output.Flush(true);
    }

    public static CatalogEntry[] Read(string path) => Parse(File.ReadAllBytes(path)).Entries;

    public static ProductCard[] ReadProducts(string path) => Parse(File.ReadAllBytes(path)).Products;

    public static CatalogEntry Add(string path, string folder, string executable, string? detectedName = null)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var relative = ValidateExecutable(folder, executable);
        var hash = Hash(Path.Combine(folder, relative));
        var name = RequiredText(detectedName ?? new DirectoryInfo(folder).Name);
        CatalogEntry? added = null;
        Change(path, entries =>
        {
            EnsureTargetFree(entries, Guid.Empty, folder, relative, hash);
            added = new(Guid.NewGuid(), folder, relative, hash, name, null, null, [], false, false);
            return [.. entries, added];
        });
        return added!;
    }

    public static CatalogEntry Edit(string path, Guid id, CatalogEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        CatalogEntry? updated = null;
        Change(path, entries =>
        {
            var index = Array.FindIndex(entries, e => e.Id == id);
            if (index < 0) throw new ArgumentException("Unknown catalog ID.");
            var current = entries[index];
            var status = Check(current);
            if (status != CatalogStatus.Available)
                throw new InvalidOperationException($"Copy is {status}; its metadata was not changed. Add a replacement as a new copy.");
            if (edit.Favorite.HasValue && edit.ToggleFavorite)
                throw new ArgumentException("Choose a favorite value or toggle.");
            var exe = edit.Executable == null ? current.Executable : ValidateExecutable(current.Path, edit.Executable);
            var hash = edit.Executable == null ? current.Sha256 : Hash(Path.Combine(current.Path, exe));
            if (edit.Executable != null)
            {
                EnsureTargetFree(entries, id, current.Path, exe, hash);
                var existing = current.Targets.FirstOrDefault(t => Paths.Equals(t.Executable, exe));
                if (existing != null && !Paths.Equals(existing.Sha256, hash))
                    throw new InvalidOperationException("The registered target has changed.");
            }
            updated = current with
            {
                DisplayName = edit.DisplayName == null ? current.DisplayName : OptionalText(edit.DisplayName),
                Category = edit.Category == null ? current.Category : OptionalText(edit.Category),
                Tags = edit.Tags == null ? current.Tags : edit.Tags.Select(RequiredText).Distinct(Paths).ToArray(),
                Favorite = edit.ToggleFavorite ? !current.Favorite : edit.Favorite ?? current.Favorite,
                Hidden = edit.Hidden ?? current.Hidden,
                Executable = exe,
                Sha256 = hash,
                Targets = edit.Executable == null || Paths.Equals(exe, current.Executable) ? current.Targets :
                    [.. current.Targets.Where(t => !Paths.Equals(t.Executable, exe)), new(current.Executable, current.Sha256)]
            };
            var result = entries.ToArray();
            result[index] = updated;
            return result;
        });
        return updated!;
    }

    public static CatalogEntry AddTarget(string path, Guid id, string executable) =>
        ChangeTargets(path, id, (entry, entries) =>
        {
            var exe = ValidateExecutable(entry.Path, executable);
            var hash = Hash(Path.Combine(entry.Path, exe));
            EnsureTargetFree(entries, id, entry.Path, exe, hash);
            if (Paths.Equals(entry.Executable, exe) || entry.Targets.Any(t => Paths.Equals(t.Executable, exe)))
                throw new InvalidOperationException("Target is already registered.");
            return entry with { Targets = [.. entry.Targets, new(exe, hash)] };
        });

    public static CatalogEntry RemoveTarget(string path, Guid id, string executable) =>
        ChangeTargets(path, id, (entry, _) =>
        {
            var target = entry.Targets.SingleOrDefault(t => Paths.Equals(t.Executable, executable))
                ?? throw new ArgumentException("Select a registered alternate target.");
            return entry with { Targets = entry.Targets.Where(t => t != target).ToArray() };
        });

    private static CatalogEntry ChangeTargets(string path, Guid id,
        Func<CatalogEntry, CatalogEntry[], CatalogEntry> edit)
    {
        CatalogEntry? updated = null;
        Change(path, entries =>
        {
            var index = Array.FindIndex(entries, e => e.Id == id);
            if (index < 0) throw new ArgumentException("Unknown catalog ID.");
            if (Check(entries[index]) != CatalogStatus.Available)
                throw new InvalidOperationException("Selected copy is not available.");
            updated = edit(entries[index], entries);
            var result = entries.ToArray();
            result[index] = updated;
            return result;
        });
        return updated!;
    }

    private static void EnsureTargetFree(CatalogEntry[] entries, Guid id, string folder, string exe, string hash)
    {
        if (entries.Where(e => e.Id != id).Any(e => AllTargets(e).Any(t =>
                Paths.Equals(TargetPath(e.Path, t.Executable), TargetPath(folder, exe)) && Paths.Equals(t.Sha256, hash))))
            throw new InvalidOperationException("This executable is already bound to another catalog entry.");
    }

    private static string TargetPath(string folder, string executable) =>
        Path.GetFullPath(Path.Combine(folder, executable));

    public static IEnumerable<CatalogTarget> AllTargets(CatalogEntry entry) =>
        new[] { new CatalogTarget(entry.Executable, entry.Sha256) }.Concat(entry.Targets);

    public static CatalogStatus Check(CatalogEntry entry)
    {
        try
        {
            var relative = ValidateExecutable(entry.Path, entry.Executable);
            return Paths.Equals(Hash(Path.Combine(entry.Path, relative)), entry.Sha256)
                ? CatalogStatus.Available : CatalogStatus.Changed;
        }
        catch (FileNotFoundException) { return CatalogStatus.Missing; }
        catch (DirectoryNotFoundException) { return CatalogStatus.Missing; }
        catch (IOException) { return CatalogStatus.Unavailable; }
        catch (UnauthorizedAccessException) { return CatalogStatus.Unavailable; }
        catch (ArgumentException) { return CatalogStatus.Unavailable; }
    }

    internal static string ValidateExecutable(string folder, string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        if (!Path.IsPathFullyQualified(folder) || Path.IsPathRooted(executable) || executable.Contains(':') ||
            executable.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part is "." or ".." or ""))
            throw new ArgumentException("Executable must be a relative path inside the copy.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var full = Path.GetFullPath(Path.Combine(root, executable));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetExtension(full), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select an .exe inside the copy.");
        // Do not follow junctions or symbolic links into another location.
        for (var item = new FileInfo(full) as FileSystemInfo; item != null;
             item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
        {
            if ((File.GetAttributes(item.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Catalog paths cannot contain reparse points.");
        }
        if (!File.Exists(full)) throw new FileNotFoundException("Executable not found.", full);
        return Path.GetRelativePath(root, full);
    }

    private static string Hash(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    private static string RequiredText(string value) =>
        OptionalText(value) ?? throw new ArgumentException("Text cannot be empty.");

    private static string? OptionalText(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static Document Parse(byte[] bytes)
    {
        Document? doc;
        try { doc = JsonSerializer.Deserialize<Document>(bytes, Json); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid catalog JSON.", ex); }
        if (doc is null || doc.Version != Version || doc.Entries is null)
            throw new InvalidDataException("Unsupported or invalid catalog.");
        ProductCards.Validate(doc.Products, doc.Entries);
        var ids = new HashSet<Guid>();
        foreach (var e in doc.Entries)
        {
            if (e is null || e.Id == Guid.Empty || !ids.Add(e.Id) ||
                string.IsNullOrWhiteSpace(e.Path) || !Path.IsPathFullyQualified(e.Path) ||
                !Paths.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(e.Path)), e.Path) ||
                string.IsNullOrWhiteSpace(e.Executable) || Path.IsPathRooted(e.Executable) || e.Executable.Contains(':') ||
                e.Executable.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(p => p is "." or ".." or "") ||
                string.IsNullOrWhiteSpace(e.DetectedName) || e.Tags is null ||
                e.Tags.Any(string.IsNullOrWhiteSpace) || e.Folders is null || e.Exclusions is null ||
                !CatalogAliases.Valid(e.Aliases) ||
                e.Targets is null || e.Targets.Any(t => t is null || !ValidTarget(t)) ||
                AllTargets(e).Select(t => t.Executable).Distinct(Paths).Count() != e.Targets.Length + 1 ||
                e.Folders.Any(f => f is null || !ValidFolder(f.Path) || string.IsNullOrWhiteSpace(f.Role)) ||
                e.Folders.Select(f => f.Path).Distinct(Paths).Count() != e.Folders.Length ||
                e.Exclusions.Any(p => !ValidFolder(p)) || e.Exclusions.Distinct(Paths).Count() != e.Exclusions.Length ||
                e.Sha256 is null ||
                e.Sha256.Length != 64 || !e.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid catalog entry.");
        }
        if (doc.Entries.SelectMany(e => AllTargets(e).Select(t => (Path: TargetPath(e.Path, t.Executable), t.Sha256)))
            .GroupBy(t => (t.Path.ToUpperInvariant(), t.Sha256.ToUpperInvariant()))
            .Any(g => g.Count() > 1))
            throw new InvalidDataException("A target is bound to multiple catalog entries.");
        return doc;
    }

    private static bool ValidTarget(CatalogTarget t) =>
        !string.IsNullOrWhiteSpace(t.Executable) && !Path.IsPathRooted(t.Executable) && !t.Executable.Contains(':') &&
        !t.Executable.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "." or ".." or "") &&
        Path.GetExtension(t.Executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
        t.Sha256 is { Length: 64 } && t.Sha256.All(Uri.IsHexDigit);

    private static bool ValidFolder(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && Paths.Equals(FullFolder(path), path);

    private static void Change(string path, Func<CatalogEntry[], CatalogEntry[]> edit) =>
        ChangeDocument(path, doc => doc with { Entries = edit(doc.Entries) });

    private static void ChangeDocument(string path, Func<Document, Document> edit)
    {
        path = Path.GetFullPath(path);
        // All writers take the same lock. Check the original bytes again before replacement.
        using var gate = new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
        var original = File.ReadAllBytes(path);
        var document = Parse(original);
        var bytes = Serialize(edit(document));
        WriteChanged(path, original, bytes);
    }

    internal static byte[] Serialize(Document document)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, Json);
        _ = Parse(bytes);
        return bytes;
    }

    private static void WriteChanged(string path, byte[] original, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(true);
            }
            SnapshotCommit.Move(temp, path, true, () =>
            {
                if (!original.SequenceEqual(File.ReadAllBytes(path)))
                    throw new IOException("Catalog changed during the edit; retry.");
            });
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

using System.Text.Json;
using CORE.Library;
using CORE.Logic.Detectors;

namespace CORE.History;

/// <summary>Missing means absent from this scan. It does not prove uninstallation.</summary>
public sealed record CollectionDelta(
    bool IsBaseline,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Unchanged,
    int SnapshotCount);

public sealed record OwnerObservation(OwnerHint Owner, DateTimeOffset LastSeenUtc, bool InLatestSnapshot);
public sealed record FolderTrace(FolderReport Folder, DateTimeOffset SnapshotUtc, OwnerObservation[] Observations);

public static class CollectionHistory
{
    private const int FormatVersion = 1;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private sealed record Snapshot(DateTimeOffset CapturedAtUtc, string[] Products);
    private sealed record HistoryFile(int Version, string Root, List<Snapshot> Snapshots);

    /// <summary>The first successful scan reports every discovered path as added.</summary>
    public static CollectionDelta Update(string root, string historyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        historyPath = Path.GetFullPath(historyPath);

        // Creating a history directory must never recreate a missing collection.
        if (!File.GetAttributes(root).HasFlag(FileAttributes.Directory))
            throw new DirectoryNotFoundException($"Ожидалась папка коллекции «{root}».");

        var parent = Path.GetDirectoryName(historyPath)
            ?? throw new ArgumentException("Укажите файл истории.", nameof(historyPath));
        Directory.CreateDirectory(parent);
        using var writerLock = new FileStream(historyPath + ".lock", FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

        var history = Read(historyPath, root);
        var previous = history.Snapshots.LastOrDefault()?.Products ?? [];
        var current = ApplicationDiscovery.Discover(root).Products.Keys.Order(Paths).ToArray();
        history.Snapshots.Add(new Snapshot(DateTimeOffset.UtcNow, current));
        Save(historyPath, history);

        return new CollectionDelta(history.Snapshots.Count == 1,
            current.Except(previous, Paths).ToArray(),
            previous.Except(current, Paths).ToArray(),
            current.Intersect(previous, Paths).ToArray(),
            history.Snapshots.Count);
    }

    // History is evidence about names, never an instruction to access a stored path.
    public static FolderTrace Trace(string directory, string historyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historyPath);
        var history = Read(Path.GetFullPath(historyPath), null);
        var latest = history.Snapshots[^1];
        var lastSeen = new Dictionary<string, Snapshot>(Paths);
        foreach (var snapshot in history.Snapshots)
            foreach (var key in snapshot.Products)
                lastSeen[key] = snapshot;

        var current = new AppLibrary();
        var former = new AppLibrary();
        foreach (var (key, snapshot) in lastSeen)
        {
            var library = ReferenceEquals(snapshot, latest) ? current : former;
            library.Append(key, new Product(Path.GetFileName(key), TypeEntity.Application, key));
        }

        var report = FolderInspector.Inspect(directory, current);
        var observations = report.Owners
            .Concat(FolderInspector.FindOwners(report.Path, former))
            .Select(owner => new OwnerObservation(owner, lastSeen[owner.Key].CapturedAtUtc,
                ReferenceEquals(lastSeen[owner.Key], latest)))
            .ToArray();
        return new(report, latest.CapturedAtUtc, observations);
    }

    private static HistoryFile Read(string path, string? root)
    {
        HistoryFile? history;
        try
        {
            using var input = File.OpenRead(path);
            history = JsonSerializer.Deserialize<HistoryFile>(input);
        }
        catch (FileNotFoundException) when (root != null)
        {
            return new HistoryFile(FormatVersion, root, []);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Не удалось прочитать JSON истории.", ex);
        }

        if (history is not { Version: FormatVersion, Snapshots.Count: > 0 } ||
            string.IsNullOrWhiteSpace(history.Root) || !Path.IsPathFullyQualified(history.Root))
            throw new InvalidDataException("Повреждённая или неподдерживаемая история коллекции.");
        if (root != null && !Paths.Equals(history.Root, root))
            throw new InvalidOperationException($"Файл истории относится к другой коллекции «{history.Root}».");

        foreach (var snapshot in history.Snapshots)
        {
            if (snapshot?.Products == null || snapshot.CapturedAtUtc == default ||
                snapshot.Products.Any(p => string.IsNullOrWhiteSpace(p) ||
                    !Paths.Equals(Path.GetDirectoryName(p), history.Root) || Path.GetFileName(p) is "" or "." or "..") ||
                snapshot.Products.Distinct(Paths).Count() != snapshot.Products.Length)
                throw new InvalidDataException("Некорректный снимок коллекции.");
        }
        return history;
    }

    private static void Save(string path, HistoryFile history)
    {
        // Keep the temporary file on the same volume so replacement is a rename.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                JsonSerializer.Serialize(output, history);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: history.Snapshots.Count > 1);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}

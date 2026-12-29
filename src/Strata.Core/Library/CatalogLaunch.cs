using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;

namespace CORE.Library;

public static partial class CatalogStore
{
    /// <summary>Starts only the explicitly selected copy, with no shell or arguments.</summary>
    public static Process Launch(string path, Guid id)
    {
        var entry = Read(path).SingleOrDefault(e => e.Id == id)
            ?? throw new ArgumentException("Unknown catalog ID.");
        string relative;
        try { relative = ValidateExecutable(entry.Path, entry.Executable); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidOperationException("Selected executable is missing. Restore the copy or register a new one.", ex);
        }
        var executable = Path.Combine(entry.Path, relative);

        // Hold the executable open without write or delete sharing through process creation.
        using var input = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexString(SHA256.HashData(input));
        if (!Paths.Equals(hash, entry.Sha256))
            throw new InvalidOperationException("Selected executable changed. Register the replacement as a new copy.");
        _ = ValidateExecutable(entry.Path, relative);
        try
        {
            return Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = entry.Path,
                UseShellExecute = false
            }) ?? throw new InvalidOperationException("The selected executable could not be started.");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not start the selected executable. Check that it is a valid Windows application and you have permission to run it. {ex.Message}", ex);
        }
    }
}

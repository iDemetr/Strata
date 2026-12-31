using CORE.Plugins.Installations;
using CORE.Plugins.Configuration;

internal static class InstallerCommands
{
    internal static string? WatchUnavailableReason(bool inputRedirected, InstallerCandidateSettings? settings)
    {
        if (inputRedirected) return "Extended installer tracking requires interactive input.";
        if (settings is null || (settings.NameSubstrings.IsDefaultOrEmpty && settings.ExactNames.Count == 0))
            return "Extended installer tracking has no configured candidate names.";
        return null;
    }

    internal static bool TryParseResponse(string? line, out Guid id, out bool accepted)
    {
        id = default;
        accepted = false;
        var parts = line?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts is not { Length: 2 }) return false;
        bool yes = parts[0].Equals("yes", StringComparison.OrdinalIgnoreCase);
        if ((!yes && !parts[0].Equals("no", StringComparison.OrdinalIgnoreCase)) ||
            !Guid.TryParse(parts[1], out id) || id == Guid.Empty) return false;
        accepted = yes;
        return true;
    }

    // The ordinary index watch owns this scope. No backend means no extended observation.
    internal static IDisposable RunWatch(bool enabled, CancellationToken cancellation, IInstallerTrackingBackend? backend = null)
    {
        if (!enabled) return new WatchScope();
        bool redirected = Console.IsInputRedirected;
        var unavailable = WatchUnavailableReason(redirected, redirected ? null : PluginSettings.Current.InstallerCandidates);
        if (unavailable is not null)
        {
            Console.Error.WriteLine($"{unavailable} Ordinary monitoring continues.");
            return new WatchScope();
        }
        backend ??= new WindowsInstallerTrackingBackend(report =>
        {
            using var output = Console.OpenStandardOutput();
            WriteReport(output, report);
        });
        return StartWatch(cancellation, new WindowsInstallerLaunchSource(), backend,
            () => Console.KeyAvailable ? Console.ReadKey(intercept: true) : null,
            Console.Error, DateTimeOffset.UtcNow);
    }

    internal static void WriteReport(Stream output, InstallerTraceReport report)
    {
        System.Text.Json.JsonSerializer.Serialize(output, report);
        output.WriteByte((byte)'\n');
        output.Flush();
    }

    internal static IDisposable StartWatch(CancellationToken cancellation, IInstallerLaunchSource source,
        IInstallerTrackingBackend backend, Func<ConsoleKeyInfo?> readKey, TextWriter error, DateTimeOffset start) =>
        new WatchScope(cancellation, source, backend, readKey, error, start);

    private sealed class WatchScope : IDisposable
    {
        private readonly CancellationTokenSource? stop;
        private readonly Task? worker;

        internal WatchScope() { }

        internal WatchScope(CancellationToken cancellation, IInstallerLaunchSource source,
            IInstallerTrackingBackend backend, Func<ConsoleKeyInfo?> readKey, TextWriter error, DateTimeOffset start)
        {
            stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            worker = Task.Run(() => RunAsync(source, backend, readKey, error, start, stop.Token));
        }

        private static async Task RunAsync(IInstallerLaunchSource source, IInstallerTrackingBackend backend,
            Func<ConsoleKeyInfo?> readKey, TextWriter error, DateTimeOffset start, CancellationToken token)
        {
            try
            {
                using var consent = new InstallerConsent(source, backend, start);
                var line = new System.Text.StringBuilder();
                while (!token.IsCancellationRequested)
                {
                    var prompts = consent.Poll();
                    token.ThrowIfCancellationRequested();
                    foreach (var prompt in prompts)
                    {
                        token.ThrowIfCancellationRequested();
                        error.WriteLine($"Installer candidate {prompt.Launch.Name}, PID {prompt.Launch.ProcessId}, started {prompt.Launch.StartedUtc:O}. " +
                            $"Type yes {prompt.Id} to enable extended tracking for this launch only, or no {prompt.Id} to decline.");
                    }
                    while (!token.IsCancellationRequested && readKey() is { } key)
                    {
                        if (token.IsCancellationRequested) break;
                        if (key.Key == ConsoleKey.Enter)
                        {
                            error.WriteLine();
                            var response = line.ToString();
                            line.Clear();
                            if (TryParseResponse(response, out var id, out var accepted))
                            {
                                if (consent.Respond(id, accepted, DateTimeOffset.UtcNow, token) && !token.IsCancellationRequested)
                                    error.WriteLine("Consent recorded for this launch.");
                            }
                        }
                        else if (key.Key == ConsoleKey.Backspace && line.Length > 0)
                        {
                            line.Length--;
                            error.Write("\b \b");
                        }
                        else if (!char.IsControl(key.KeyChar) && line.Length < 100)
                        {
                            line.Append(key.KeyChar);
                            error.Write(key.KeyChar);
                        }
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(500), token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                error.WriteLine($"Extended installer tracking stopped: {ex.Message}. Ordinary monitoring continues.");
            }
        }

        public void Dispose()
        {
            try
            {
                stop?.Cancel();
                worker?.GetAwaiter().GetResult();
            }
            finally { stop?.Dispose(); }
        }
    }
}

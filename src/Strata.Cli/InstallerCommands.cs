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
    internal static IDisposable RunWatch(bool enabled, IInstallerTrackingBackend? backend = null)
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
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report)));
        return new WatchScope(backend);
    }

    private sealed class WatchScope : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private readonly Task? worker;

        internal WatchScope() { }

        internal WatchScope(IInstallerTrackingBackend backend)
        {
            var start = DateTimeOffset.UtcNow;
            worker = Task.Run(() => RunAsync(backend, start, stop.Token));
        }

        private static async Task RunAsync(IInstallerTrackingBackend backend, DateTimeOffset start, CancellationToken token)
        {
            try
            {
                var source = new WindowsInstallerLaunchSource();
                using var consent = new InstallerConsent(source, backend, start);
                var line = new System.Text.StringBuilder();
                while (!token.IsCancellationRequested)
                {
                    foreach (var prompt in consent.Poll())
                    {
                        Console.Error.WriteLine($"Installer candidate {prompt.Launch.Name}, PID {prompt.Launch.ProcessId}, started {prompt.Launch.StartedUtc:O}. " +
                            $"Type yes {prompt.Id} to enable extended tracking for this launch only, or no {prompt.Id} to decline.");
                    }
                    while (!token.IsCancellationRequested && Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(intercept: true);
                        if (token.IsCancellationRequested) break;
                        if (key.Key == ConsoleKey.Enter)
                        {
                            Console.Error.WriteLine();
                            var response = line.ToString();
                            line.Clear();
                            if (TryParseResponse(response, out var id, out var accepted))
                            {
                                if (!token.IsCancellationRequested && consent.Respond(id, accepted, DateTimeOffset.UtcNow))
                                    Console.Error.WriteLine("Consent recorded for this launch.");
                            }
                        }
                        else if (key.Key == ConsoleKey.Backspace && line.Length > 0)
                        {
                            line.Length--;
                            Console.Error.Write("\b \b");
                        }
                        else if (!char.IsControl(key.KeyChar) && line.Length < 100)
                        {
                            line.Append(key.KeyChar);
                            Console.Error.Write(key.KeyChar);
                        }
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(500), token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Console.Error.WriteLine($"Extended installer tracking stopped: {ex.Message}. Ordinary monitoring continues.");
            }
        }

        public void Dispose()
        {
            try
            {
                stop.Cancel();
                worker?.GetAwaiter().GetResult();
            }
            finally { stop.Dispose(); }
        }
    }
}

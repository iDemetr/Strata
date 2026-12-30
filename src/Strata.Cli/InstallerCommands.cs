using CORE.Plugins.Installations;

internal static class InstallerCommands
{
    // The ordinary index watch owns this scope. No backend means no extended observation.
    internal static IDisposable RunWatch(bool enabled, IInstallerTrackingBackend? backend = null)
    {
        if (!enabled) return new WatchScope();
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
            var source = new WindowsInstallerLaunchSource();
            using var consent = new InstallerConsent(source, backend, start);
            var line = new System.Text.StringBuilder();
            var interactive = !Console.IsInputRedirected;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    foreach (var prompt in consent.Poll())
                    {
                        Console.Error.WriteLine($"Installer candidate {prompt.Launch.Name}, PID {prompt.Launch.ProcessId}, started {prompt.Launch.StartedUtc:O}. " +
                            $"Type yes {prompt.Id} to enable extended tracking for this launch only, or no {prompt.Id} to decline.");
                    }
                    while (interactive && Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(intercept: true);
                        if (key.Key == ConsoleKey.Enter)
                        {
                            Console.Error.WriteLine();
                            var parts = line.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                            line.Clear();
                            if (parts.Length == 2 &&
                                (parts[0].Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                                 parts[0].Equals("no", StringComparison.OrdinalIgnoreCase)) &&
                                Guid.TryParse(parts[1], out var id))
                            {
                                var accepted = parts[0].Equals("yes", StringComparison.OrdinalIgnoreCase);
                                if (consent.Respond(id, accepted, DateTimeOffset.UtcNow))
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
            stop.Cancel();
            worker?.GetAwaiter().GetResult();
            stop.Dispose();
        }
    }
}

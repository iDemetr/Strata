using CORE.Modules;

internal static class MonitorCommands
{
    internal readonly record struct WatchOptions(string Index, bool Metadata, bool Installers);

    internal static WatchOptions ParseWatch(string[] args)
    {
        const string usage = "index watch <index> [--metadata] [--installers]";
        if (args.Length < 3 || args[0] != "index" || args[1] != "watch" ||
            string.IsNullOrWhiteSpace(args[2]) || args[2].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException(usage);
        bool metadata = false, installers = false;
        foreach (var option in args.Skip(3))
        {
            if (option == "--metadata" && !metadata) metadata = true;
            else if (option == "--installers" && !installers) installers = true;
            else throw new ArgumentException(usage);
        }
        return new(args[2], metadata, installers);
    }

    internal static bool Run(string[] args, ModuleRegistry modules)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "watch") return false;
        var options = ParseWatch(args);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            using var monitor = modules.OpenIndexMonitor(options.Index, options.Metadata);
            using var installers = InstallerCommands.RunWatch(options.Installers, cancellation.Token);
            Console.Error.WriteLine("Monitoring saved index roots. Press Ctrl+C to stop.");
            monitor.Run(cancellation.Token, n => Console.Error.WriteLine($"{n.Status}: {n.Root}"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { Console.CancelKeyPress -= cancel; }
        return true;
    }
}

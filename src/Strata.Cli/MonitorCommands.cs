using CORE.Modules;

internal static class MonitorCommands
{
    internal static bool Run(string[] args, ModuleRegistry modules)
    {
        if (args.Length < 2 || args[0] != "index" || args[1] != "watch") return false;
        if (args.Length != 3 && !(args.Length == 4 && args[3] == "--installers"))
            throw new ArgumentException("index watch <index> [--installers]");
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            using var monitor = modules.OpenIndexMonitor(args[2]);
            using var installers = InstallerCommands.RunWatch(args.Length == 4);
            Console.Error.WriteLine("Monitoring saved index roots. Press Ctrl+C to stop.");
            monitor.Run(cancellation.Token, n => Console.Error.WriteLine($"{n.Status}: {n.Root}"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { Console.CancelKeyPress -= cancel; }
        return true;
    }
}

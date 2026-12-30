#:property PublishAot=false

using System.Diagnostics;

const string project = "src/Strata.Cli/Strata.Cli.csproj";
if (args.Length != 0 || !File.Exists(project))
{
    Console.Error.WriteLine("Run Smoke.cs from the Strata repository root without arguments.");
    return 2;
}

var root = Directory.CreateTempSubdirectory("StrataSmoke-");
try
{
    string Folder(string relativePath, params string[] files)
    {
        var path = root.CreateSubdirectory(relativePath).FullName;
        foreach (var file in files)
            File.WriteAllText(Path.Combine(path, file), "");
        return path;
    }

    var output = Folder("cli");
    await Run("build", project, "--output", output);
    var cli = Path.Combine(output, "Strata.Cli.dll");
    var apps = Folder("Apps");
    var game = Folder("Apps/Star Voyage", "StarVoyage.exe", "UnityPlayer.dll");
    var editor = Folder("Apps/InkPad", "InkPad.exe", "settings.json");
    Folder("Apps/Maintenance", "setup.exe");
    Folder("Apps/Archive/bin", "Nested.exe");
    var saves = Folder("Data/Star Voyage/Saves", "slot.sav");
    var history = Path.Combine(root.FullName, "history.json");

    var scan = await Run(cli, "scan", apps, "--inspect", saves);
    Check(scan.Contains("Найдено программ и игр — 2") &&
          scan.Contains($"Игра · Star Voyage — {game}") &&
          scan.Contains($"Программа · InkPad — {editor}"),
        "scan should find exactly the game and editor", scan);
    Check(scan.Contains(saves) && scan.Any(line => line.StartsWith("Сохранения [Saves, 1]")) &&
          scan.Contains("Возможный владелец") && scan.Any(line => line.StartsWith($"{game} — ")),
        "scan --inspect should link the saves only to Star Voyage", scan);

    var first = await Run(cli, "snapshot", apps, history);
    Check(first.Contains("Снимок №1 · Без изменений — 0") &&
          first.Contains($"Обнаружено · {game}") && first.Contains($"Обнаружено · {editor}"),
        "snapshot should record both products in the baseline", first);

    Directory.Move(game, Path.Combine(root.FullName, "Moved"));
    var second = await Run(cli, "snapshot", apps, history);
    Check(second.Contains("Снимок №2 · Без изменений — 1") &&
          second.Contains($"Больше не обнаружено · {game}"),
        "snapshot should report the missing game and one unchanged product", second);

    var before = File.ReadAllBytes(history);
    var trace = await Run(cli, "trace", saves, history);
    Check(trace.Any(line => line.StartsWith($"Только в истории · {game} · ")),
        "trace should identify Star Voyage as a former owner", trace);
    Check(before.SequenceEqual(File.ReadAllBytes(history)), "trace changed the history file", trace);

    Console.WriteLine("PASS  scan --inspect, two snapshots, and read-only trace");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"FAIL  {error.Message}");
    return 1;
}
finally
{
    root.Delete(recursive: true);
}

static void Check(bool success, string expectation, string[] lines)
{
    if (!success)
        throw new InvalidOperationException($"{expectation}{Environment.NewLine}{string.Join(Environment.NewLine, lines)}");
}

static async Task<string[]> Run(params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false,
        // Share the caller's console code page with the child and its stdout reader.
        RedirectStandardOutput = true
    };
    foreach (var argument in arguments)
        start.ArgumentList.Add(argument);

    using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet.");
    var text = await process.StandardOutput.ReadToEndAsync();
    await process.WaitForExitAsync();
    if (process.ExitCode != 0)
        throw new InvalidOperationException($"dotnet {string.Join(" ", arguments)} exited with {process.ExitCode}.{Environment.NewLine}{text}");
    return text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}

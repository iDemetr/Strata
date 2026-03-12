using System;
using System.Text;
using System.Collections.Generic;

namespace ConsoleApp1.SystemWatcher.Applications;

internal class AppLibrary
{
    //internal Dictionary<string, App> library { get; } = new();

    readonly Dictionary<string, Namespace> _namespaces = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Product> _products = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Release> _releases = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ArtifactBase> _artifacts = new(StringComparer.OrdinalIgnoreCase);

    internal AppLibrary() { }

    internal void Append(App app)
    {
        library.TryAdd(app.Name, app);
    }

    internal App Set(string appName, TypeDir type, string value)
    {
        App app = Get(appName) ?? new App(appName);
        app.SetDir(type, value);
        library.TryAdd(appName, app);
        return app;
    }

    internal App? Get(string appName)
    {
        var test = library.FirstOrDefault(app =>
            app.Key == appName || app.Value.Alliases.Contains(appName)
        );

        return test.Value ?? null;
    }

    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        foreach (var app in library)
        {
            sb.AppendLine(app.Value.ToString());
        }
        return sb.ToString();
    }
}

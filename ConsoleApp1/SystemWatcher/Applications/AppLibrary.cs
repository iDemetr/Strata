using System;
using System.Text;
using System.Collections.Generic;

namespace ConsoleApp1.SystemWatcher.Applications;

internal class AppLibrary
{
    // ── Состояние ─────────────────────────────────────────────────────────────

    readonly Dictionary<string, Namespace> _namespaces = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Product> _products = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Release> _releases = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ArtifactBase> _artifacts = new(StringComparer.OrdinalIgnoreCase);

    // ── Публичные результаты ──────────────────────────────────────────────────

    public IReadOnlyDictionary<string, Namespace> Namespaces => _namespaces;
    public IReadOnlyDictionary<string, Product> Products => _products;
    public IReadOnlyDictionary<string, Release> Releases => _releases;
    public IReadOnlyDictionary<string, ArtifactBase> Artifacts => _artifacts;

    // ── Конструктор ───────────────────────────────────────────────────────────
    internal AppLibrary() { }

    internal void Append(string key, Namespace value)
    {
        _namespaces.Add(key, value);
    }

    internal void Append(string key, Product value)
    {
        _products.Add(key, value);
    }

    internal void Append(string key, Release value)
    {
        _releases.Add(key, value);
    }

    internal void Append(string key, ArtifactBase value)
    {
        _artifacts.Add(key, value);
    }

    //internal App Set(string appName, TypeDir type, string value)
    //{
    //    App app = Get(appName) ?? new App(appName);
    //    app.SetDir(type, value);
    //    library.TryAdd(appName, app);
    //    return app;
    //}

    internal bool TryGetNamespace(string key, out Namespace ns)
    {
        ns = _namespaces.FirstOrDefault(kvp =>
            kvp.Key == key || kvp.Value.Alliases.Contains(key)
        ).Value;
        
        return ns is not null;
    }

    internal bool TryGetApp(string appName, out Product product)
    {
        product = _products.FirstOrDefault(kvp =>
            kvp.Key == appName || kvp.Value.Alliases.Contains(appName)
        ).Value;

        return product is not null;
    }

    internal bool TryGetRelease(string key, out Release release)
    {
        return _releases.TryGetValue(key, out release);        
    }

    internal bool TryGetArtifact(string key, out ArtifactBase artifact)
    {
        return _artifacts.TryGetValue(key, out artifact);
    }

    public override string ToString()
    {
        StringBuilder sb = new StringBuilder();
        foreach (var app in _namespaces)
        {
            sb.AppendLine(app.Value.ToString());
        }
        return sb.ToString();
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

using Index = ConsoleApp1.SystemWatcher.Indexer.Index;

namespace ConsoleApp1.SystemWatcher.Applications;

public enum TypeDir
{
    Repos, Install, Data, UserData, Config, Binaries, Cache, Logs, Salt, Temp, Ambiguous, Unknow
}

public enum TypeEntity
{
    MetaApp, System, Application, Browser, SDK, Tool, Game, Unknow, Component
}

public sealed class Namespace
{
    /// <summary>
    /// 
    /// </summary>
    public string Id;
    /// <summary>
    /// 
    /// </summary>
    public List<Product> Products = new();
    /// <summary>
    /// 
    /// </summary>
    public List<string> Alliases { get; set; } = new();
    /// <summary>
    /// 
    /// </summary>
    public HashSet<string> Fingerprint { get; set; } = new();
}

public sealed class Product(Namespace parent, string name)
{
    /// <summary>
    /// 
    /// </summary>
    public Namespace Namespace = parent;
    /// <summary>
    /// 
    /// </summary>
    public string Name = name;
    /// <summary>
    /// Главный путь до данных - кешей и логов
    /// </summary>
    //public string DataDir { get; private set; }
    /// <summary>
    /// 
    /// </summary>
    public List<string> Alliases { get; set; } = new();
    /// <summary>
    /// 
    /// </summary>
    public HashSet<string> Fingerprint { get; set; } = new();
    /// <summary>
    /// Обнаруженные записи в реестре
    /// </summary>
    public List<string> RegistryRoots { get; } = new();
    /// <summary>
    /// Источник приложения - пакетный менеджер, Windows Store, Steam, Manual
    /// </summary>
    public string Source { get; set; }
    /// <summary>
    /// Общий занимаемый объем продуктом
    /// </summary>
    public int Size { get; set; } = -1;
    /// <summary>
    /// 
    /// </summary>
    public List<Release> Releases = new();
}

public sealed class Release(string channel, Version vers, Product parent)
{
    /// <summary>
    /// 
    /// </summary>
    public Product Product = parent;
    /// <summary>
    /// 
    /// </summary>
    public Version Version = vers;
    /// <summary>
    /// 
    /// </summary>
    public string Channel = channel;
    /// <summary>
    /// 
    /// </summary>
    public int Size { get; set; } = -1;
    /// <summary>
    /// 
    /// </summary>
    public List<Artifact> Artifacts = new();
}

public sealed class Artifact(Release parent, string path, TypeEntity type)
{
    /// <summary>
    /// 
    /// </summary>
    public Release Release = parent;
    /// <summary>
    /// 
    /// </summary>
    public string Path = path;
    /// <summary>
    /// 
    /// </summary>
    public Architecture Arch;
    /// <summary>
    /// 
    /// </summary>
    //public string Build;
    /// <summary>
    /// Тип артифакта
    /// </summary>
    public TypeEntity Type = type;
    /// <summary>
    /// 
    /// </summary>
    public int Size { get; set; } = -1;
    /// <summary>
    /// 
    /// </summary>
    public Index Index { get; set; }
    /// <summary>
    /// 
    /// </summary>
    public List<Component> Components = new();
}

public sealed class Component(Artifact parent, string name, string path, TypeEntity type)
{
    /// <summary>
    /// 
    /// </summary>
    public Artifact Artifact = parent;
    /// <summary>
    /// 
    /// </summary>
    public string Name = name;
    /// <summary>
    /// 
    /// </summary>
    public string Path = path;
    /// <summary>
    /// Тип компонента
    /// </summary>
    public TypeEntity Type = type;
    /// <summary>
    /// 
    /// </summary>
    public int Size { get; set; } = -1;
}
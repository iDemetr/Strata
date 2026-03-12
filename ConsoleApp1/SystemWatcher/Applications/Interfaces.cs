using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

using Index = ConsoleApp1.SystemWatcher.Indexer.Index;

namespace ConsoleApp1.SystemWatcher.Applications;

/// <summary>
/// Перечисление типов артифактов продукции в файловой системе
/// </summary>
public enum TypeArtifact
{
    Repos, Install, Entity, Data, UserData, Config, Binaries, Package, Cache, Logs, Salt, Temp, Ambiguous, Unknow
}

/// <summary>
/// Перечисление типов продукции в системе
/// </summary>
public enum TypeEntity
{
    System, Application, Browser, SDK, Tool, Game, Unknow, Component, Uninstaller, Updater
}

/// <summary>
/// Домен группы продукции, содержит синонимы, продукцию и связанные артифакты в системе.
/// </summary>
public sealed class Namespace(string name)
{
    /// <summary>
    /// 
    /// </summary>
    public string ID = name;
    /// <summary>
    /// 
    /// </summary>
    public List<Product> Products = new();
    /// <summary>
    /// Общие артифакты домена, не относящиеся к какому-либо продукту
    /// </summary>
    public List<ArtifactBase> Artifacts = new();
    /// <summary>
    /// 
    /// </summary>
    public List<string> Alliases { get; set; } = new();
    /// <summary>
    /// 
    /// </summary>
    public HashSet<string> Fingerprint { get; set; } = new();
}

/// <summary>
/// Продукция (приложение) обнаруженное в файловой системе на этапе сканера
/// Агрегирует всевозможные артифакты связанные с программой - все версии и директории, а также записи реестра.
/// Содержит классификацию продкута, отпечаток по ключевым словам и синонимичные названия в ФС, а также занимаемый объем и тип установки.
/// </summary>
/// <param name="parent"></param>
/// <param name="name"></param>
/// <param name="type"></param>
public sealed class Product(Namespace parent, string name, TypeEntity type)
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
    /// 
    /// </summary>
    public TypeEntity Type { get; set; } = type;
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

/// <summary>
/// Конкретный выпуск продукта - с конкрентной версией и веткой
/// </summary>
/// <param name="channel"></param>
/// <param name="vers"></param>
/// <param name="parent"></param>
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
    public List<ReleaseArtifact> Artifacts = new();
}

/// <summary>
/// Представляет собой ссылку и индекс конрентой директории в файловой системы.
/// </summary>
/// <param name="path"></param>
/// <param name="type"></param>
public abstract class ArtifactBase(string path, TypeArtifact type)
{
    /// <summary>
    /// 
    /// </summary>
    public string Path = path;
    /// <summary>
    /// Тип артифакта
    /// </summary>
    public TypeArtifact Type = type;
    /// <summary>
    /// 
    /// </summary>
    public int Size { get; set; } = -1;
    /// <summary>
    /// 
    /// </summary>
    public Index Index { get; set; }
}

/// <summary>
/// Произвольный артифакт продукта - может быть произвольного типа - кеши, логи, 
/// какая угодна папка или файл, имеющий отношение к продукту
/// </summary>
/// <param name="product"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public class ProductArtifact(Product? product, string path, TypeArtifact type) :ArtifactBase(path, type)
{
    /// <summary>
    /// Ссыла на продукт
    /// </summary>
    public Product? Product { get; set; } = product;
}

/// <summary>
/// Релизный артифакт продукта - как правило InstallDir продукта
/// </summary>
/// <param name="parent"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public class ReleaseArtifact(Release parent, string path, TypeArtifact type) : ArtifactBase(path, type)
{
    /// <summary>
    /// 
    /// </summary>
    public Release Release = parent;
    /// <summary>
    /// 
    /// </summary>
    public Architecture Arch;
    /// <summary>
    /// 
    /// </summary>
    public List<Component> Components = new();
}

/// <summary>
/// Вспомогательные программы релиза - инсталяторы, обновляторы, SDK и прочие подпрограммы
/// </summary>
/// <param name="parent"></param>
/// <param name="name"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class Component(ReleaseArtifact parent, string name, string path, TypeEntity type)
{
    /// <summary>
    /// 
    /// </summary>
    public ReleaseArtifact Artifact = parent;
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
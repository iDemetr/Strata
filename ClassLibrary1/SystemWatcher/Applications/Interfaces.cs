
using System.Runtime.InteropServices;

using CORE.Helpers;

using Index = CORE.SystemWatcher.Indexer.Index;

namespace CORE.SystemWatcher.Applications;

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
    System, Application, Browser, SDK, Tool, Game, Unknow, Component, Installer, Uninstaller, Updater
}

public interface ILogicEntity
{
    /// <summary>
    /// 
    /// </summary>
    public string Name { get; init; }
    /// <summary>
    /// 
    /// </summary>
    public List<string> Alliases { get; set; }
    /// <summary>
    /// 
    /// </summary>
    public HashSet<string> Fingerprint { get; set; }

    /// <summary>
    /// Объект создан из бесхозного пути — не подтверждённый детектором.
    /// Вероятно остаточные данные удалённой программы или неизвестное приложение.
    /// </summary>
    public bool IsGhost { get; set; }
}

/// <summary>
/// Домен группы продукции, содержит синонимы, продукцию и связанные артифакты в системе.
/// </summary>
public sealed class Namespace : ILogicEntity
{
    public string Name { get; init; }
    public List<string> Alliases { get; set; } = new();
    public HashSet<string> Fingerprint { get; set; } = new();
    public bool IsGhost { get; set; } = false;

    /// <summary>
    /// 
    /// </summary>
    public List<Product> Products { get; init; } = new();
    /// <summary>
    /// Общие артифакты домена, не относящиеся к какому-либо продукту
    /// </summary>
    public List<ArtifactBase> Artifacts { get; init; } = new();

    public Namespace(string name)
    {
        Name = name;

        Alliases.Add(Tokenizer.Normalize(name));
    }

    public override string ToString()
    {
        var strArtf = Artifacts.Any() ? $"\n    Artifacts:\n{string.Join("\n", Artifacts.Select(x=>x.ToString("\t\t")))}" : "";
        var strProd = Products.Any() ? $"\n    Products:\n{string.Join("\n", Products.Select(x => x.ToString("\t\t")))}" : "";

        return $"""
            Namespace: {Name}
                Alliases:       {string.Join(" | ", Alliases)}
                Fingerprint:    {string.Join(" | ", Fingerprint)}{strArtf}{strProd}
            """;
    }
}

/// <summary>
/// Продукция (приложение) обнаруженная в файловой системе на этапе сканера
/// Агрегирует всевозможные артифакты связанные с программой - все версии и директории, а также записи реестра.
/// Содержит классификацию продкута, отпечаток по ключевым словам и синонимичные названия в ФС, а также занимаемый объем и тип установки.
/// </summary>
/// <param name="parent"></param>
/// <param name="name"></param>
/// <param name="type"></param>
public sealed class Product : ILogicEntity
{
    public string Name { get; init; }
    public List<string> Alliases { get; set; } = new();
    public HashSet<string> Fingerprint { get; set; } = new();
    public bool IsGhost { get; set; } = false;

    /// <summary>
    /// 
    /// </summary>
    public Namespace? Namespace { get; set; }
    /// <summary>
    /// 
    /// </summary>
    public string Key { get; set; }
    /// <summary>
    /// 
    /// </summary>
    public TypeEntity Type { get; set; }
    /// <summary>
    /// Обнаруженные записи в реестре
    /// </summary>
    public List<string> RegistryRoots { get; init; } = new();
    /// <summary>
    /// Источник приложения - пакетный менеджер, Windows Store, Steam, Manual
    /// </summary>
    public string Source { get; set; }
    /// <summary>
    /// Общий занимаемый объем продуктом
    /// </summary>
    public int Size { get; set; } = -1;

    /// <summary>
    /// Общие артифакты продукта, не относящиеся к какому-либо релизу
    /// </summary>
    public List<ProductArtifact> Artifacts { get; init; } = new();
    /// <summary>
    /// 
    /// </summary>
    public List<ProductComponent> Components { get; init; } = new();
    /// <summary>
    /// 
    /// </summary>
    public List<Release> Releases { get; init; } = new();

    public Product(string name, TypeEntity type, string key, Namespace? parent = null)
    {
        Name = name;
        Key = key;
        Type = type;
        Namespace = parent;

        Alliases.Add(Tokenizer.Normalize(name));
    }

    public string ToString(string tabs)
    {
        string ttabs = $"{tabs}\t";

        string strArtf  = Artifacts.Any()       ? $"\n{tabs}  Artifacts: \n{string.Join("\n", Artifacts.Select(x => x.ToString(ttabs)))}"   : "";
        string strReg   = RegistryRoots.Any()   ? $"\n{tabs}  Registr: \n{ttabs}-{string.Join($"\n{ttabs}-", RegistryRoots)}"               : "";
        string strComp  = Components.Any()      ? $"\n{tabs}  Components: \n{string.Join("\n", Components.Select(x => x.ToString(ttabs)))}" : ""; 
        string strRls   = Releases.Any()        ? $"\n{tabs}  Releases: \n{string.Join("\n", Releases.Select(x => x.ToString(ttabs)))}"     : "";

        return $"""
            {tabs}Product: {Name}
            {tabs}  Type: {Type}
            {tabs}  Source: {Source}
            {tabs}  Size: {Size}    
            {tabs}  Alliases:       {string.Join(" | ", Alliases)}
            {tabs}  Fingerprint:    {string.Join(" | ", Fingerprint)} {strReg}{strArtf}{strComp}{strRls}
            """;
    }
}

/// <summary>
/// Конкретный выпуск продукта - с конкрентной версией и веткой
/// </summary>
/// <param name="channel"></param>
/// <param name="vers"></param>
/// <param name="parent"></param>
public sealed class Release(string channel, Version vers, Product parent, string key)
{
    /// <summary>
    /// 
    /// </summary>
    public string Key = key;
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

    public string ToString(string tabs)
    {
        var ttabs = $"{tabs}\t";
        return $"""
            {tabs}Release: V: {Version} Channel: {Channel}
            {tabs}Size: {Size}
            {tabs}Artifacts: 
            {string.Join("\n", Artifacts.Select(x=>x.ToString(ttabs)))}
            """;
    }  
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
    public Architecture Arch;
    /// <summary>
    /// 
    /// </summary>
    public Index Index { get; set; }

    public virtual string ToString(string tabs)
    {
        return $"""
            Artifact: Type: {Type}
            {tabs}  Path: {Path}
            {tabs}  Arch: {Arch} | Size: {Size}   
            """;
    }
}

/// <summary>
/// Произвольный артифакт продукта - может быть произвольного типа - кеши, логи, 
/// какая угодна папка или файл, имеющий отношение к продукту
/// </summary>
/// <param name="product"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class ProductArtifact(Product? product, string path, TypeArtifact type) :ArtifactBase(path, type)
{
    /// <summary>
    /// Ссыла на продукт
    /// </summary>
    public Product? Product { get; set; } = product;

    public override string ToString(string tabs)
    {
        return $"""
            {tabs}Product{base.ToString(tabs)}
            """;
    }
}

/// <summary>
/// Произвольный артифакт домена - может быть произвольного типа - кеши, логи, 
/// какая угодна папка или файл, имеющий отношение к неустановленному продукту домена
/// </summary>
/// <param name="ns"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class NSArtifact(Namespace? ns, string path, TypeArtifact type) :ArtifactBase(path, type)
{
    /// <summary>
    /// Ссыла на пространство\домен
    /// </summary>
    public Namespace? Ns { get; set; } = ns;

    public override string ToString(string tabs)
    {
        return $"""
            {tabs}NS{base.ToString(tabs)}
            """;
    }
}

/// <summary>
/// Релизный артифакт продукта - как правило InstallDir продукта
/// </summary>
/// <param name="parent"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class ReleaseArtifact(Release parent, string path, TypeArtifact type) : ArtifactBase(path, type)
{
    /// <summary>
    /// 
    /// </summary>
    public Release Release = parent;
    /// <summary>
    /// 
    /// </summary>
    public List<ReleaseComponent> Components = new();

    public override string ToString(string tabs)
    {
        string ttabs = $"{tabs}\t";

        var strComp = Components.Any() ? $"\n{tabs}  Components:\n{string.Join("\n", Components.Select(x => x.ToString(ttabs)))}" : "";

        return $"""
            {tabs}Release{base.ToString(tabs)}{strComp}            
            """;
    }
}

/// <summary>
/// Вспомогательные программы - инсталяторы, обновляторы, SDK и прочие подпрограммы
/// </summary>
/// <param name="name"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public abstract class ComponentBase(string name, string path, TypeEntity type)
{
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

    public virtual string ToString(string tabs)
    {
        return $"""
            Component: {Name}
            {tabs}  Path: {Path}
            {tabs}  Type: {Type}
            {tabs}  Size: {Size}
            """;
    }
}

/// <summary>
/// Вспомогательные программы релиза
/// </summary>
/// <param name="parent"></param>
/// <param name="name"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class ReleaseComponent(ReleaseArtifact parent, string name, string path, TypeEntity type) : ComponentBase(name, path, type)
{
    /// <summary>
    /// 
    /// </summary>
    public ReleaseArtifact Artifact = parent;

    public override string ToString(string tabs)
    {
        return $"""
            {tabs}Release{base.ToString(tabs)}
            """;
    }
}

/// <summary>
/// Вспомогательные программы продукта, не относящиеся к конкрентному релизу
/// </summary>
/// <param name="parent"></param>
/// <param name="name"></param>
/// <param name="path"></param>
/// <param name="type"></param>
public sealed class ProductComponent(Product parent, string name, string path, TypeEntity type) : ComponentBase(name, path, type)
{
    /// <summary>
    /// 
    /// </summary>
    public Product Product = parent;

    public override string ToString(string tabs)
    {
        return $"""
            {tabs}Product{base.ToString(tabs)}
            """;
    }
}
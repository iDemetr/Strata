using CORE.Modules;

namespace CORE.Library;

internal interface ISearchModule : IStrataModule, IDiscoverySearch { }

internal sealed class TextSearchModule() : StrataModule(ModuleRegistry.SearchModule,
    "Library text search", ModuleKind.Search, "Searches observed library entries by name, path and type."), ISearchModule
{
    public DiscoveryEntry[] Search(IReadOnlyList<DiscoveryEntry> entries, string query) =>
        entries.Where(e => e.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            e.Path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            e.Type.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
}

internal sealed class ModuleDiscoverySearch(ModuleRegistry modules) : IDiscoverySearch
{
    public DiscoveryEntry[] Search(IReadOnlyList<DiscoveryEntry> entries, string query) =>
        modules.SearchEntries(entries, query);
}
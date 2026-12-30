using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Library;

namespace CORE.Modules;

internal sealed class IndexedCardsModule() : StrataModule(ModuleRegistry.IndexedCardsModuleId,
    "Indexed library cards", ModuleKind.Library, "Projects saved index observations into library cards."), IIndexedCardsModule
{
    public IndexedCardReport Build(PathIndexDocument index, IReadOnlyList<UnconventionalSource>? sources,
        ProductCatalog? catalog, IReadOnlyList<InstallationPassport>? passports,
        IReadOnlyList<IndexedPackageRecord>? packages, ModuleRegistry modules, bool includeRegistry,
        IReadOnlyList<IndexedIdentityProof>? identityProofs) =>
        IndexedCards.Build(index, sources, catalog, passports, packages, modules, includeRegistry, identityProofs);
}

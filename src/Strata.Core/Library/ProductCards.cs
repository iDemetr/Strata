namespace CORE.Library;

public enum ProductKind { Application, SystemComponent, Runtime }

/// <summary>A user-confirmed display group, independent of installation identities.</summary>
public sealed record ProductCard(Guid Id, string Name, ProductKind Kind);

public sealed record ProductCardView(ProductCard Card, CatalogEntry[] Copies);
public sealed record ProductCatalog(ProductCard[] Products, CatalogEntry[] Entries);

public static class ProductCards
{
    public static void Validate(ProductCard[]? products, CatalogEntry[] entries)
    {
        if (products == null || products.Any(p => p == null || p.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(p.Name) || !Enum.IsDefined(p.Kind)) ||
            products.Select(p => p.Id).Distinct().Count() != products.Length)
            throw new InvalidDataException("Invalid product cards.");
        var ids = products.Select(p => p.Id).ToHashSet();
        if (entries.Any(e => e == null || e.ProductId is Guid id && !ids.Contains(id) ||
                e != null && e.UserVersion != null && string.IsNullOrWhiteSpace(e.UserVersion)))
            throw new InvalidDataException("Invalid product association or user version.");
    }

    public static CatalogEntry[] Assign(CatalogEntry[] entries, ProductCard[] products,
        Guid copyId, Guid? productId, bool confirmed)
    {
        if (!confirmed) throw new ArgumentException("Explicit product association confirmation is required.");
        Validate(products, entries);
        if (productId.HasValue && !products.Any(p => p.Id == productId))
            throw new ArgumentException("Unknown product card.");
        var index = Array.FindIndex(entries, e => e.Id == copyId);
        if (index < 0) throw new ArgumentException("Unknown catalog ID.");
        var result = entries.ToArray();
        result[index] = result[index] with { ProductId = productId };
        return result;
    }

    public static bool IsSystem(CatalogEntry entry, IEnumerable<ProductCard> products) =>
        entry.ProductId is Guid id && products.Any(p => p.Id == id &&
            p.Kind is ProductKind.SystemComponent or ProductKind.Runtime);

    public static IEnumerable<CatalogEntry> Visible(IEnumerable<CatalogEntry> entries,
        IEnumerable<ProductCard> products, bool includeSystem = false)
    {
        var cards = products.ToArray();
        return entries.Where(e => includeSystem || !IsSystem(e, cards));
    }

    public static ProductCardView[] Views(IEnumerable<ProductCard> products, IEnumerable<CatalogEntry> entries) =>
        products.Select(p => new ProductCardView(p, entries.Where(e => e.ProductId == p.Id).ToArray())).ToArray();
}

public static partial class CatalogStore
{
    public static ProductCatalog ReadCatalog(string path)
    {
        var doc = Parse(File.ReadAllBytes(path));
        return new(doc.Products, doc.Entries);
    }

    public static ProductCard CreateProduct(string path, string name, ProductKind kind)
    {
        var card = new ProductCard(Guid.NewGuid(), RequiredText(name), kind);
        ChangeDocument(path, doc => doc with { Products = [.. doc.Products, card] });
        return card;
    }

    public static ProductCard EditProduct(string path, Guid id, string name, ProductKind kind)
    {
        var card = new ProductCard(id, RequiredText(name), kind);
        ChangeDocument(path, doc =>
        {
            if (!doc.Products.Any(p => p.Id == id)) throw new ArgumentException("Unknown product card.");
            return doc with { Products = doc.Products.Select(p => p.Id == id ? card : p).ToArray() };
        });
        return card;
    }

    public static CatalogEntry AssignProduct(string path, Guid copyId, Guid? productId, bool confirmed)
    {
        CatalogEntry? updated = null;
        ChangeDocument(path, doc =>
        {
            var entries = ProductCards.Assign(doc.Entries, doc.Products, copyId, productId, confirmed);
            updated = entries.Single(e => e.Id == copyId);
            if (productId.HasValue && Check(updated) != CatalogStatus.Available)
                throw new InvalidOperationException("Only an available copy can be assigned to a product.");
            return doc with { Entries = entries };
        });
        return updated!;
    }

    public static CatalogEntry SetUserVersion(string path, Guid copyId, string? version)
    {
        CatalogEntry? updated = null;
        Change(path, entries =>
        {
            var index = Array.FindIndex(entries, e => e.Id == copyId);
            if (index < 0) throw new ArgumentException("Unknown catalog ID.");
            if (Check(entries[index]) != CatalogStatus.Available)
                throw new InvalidOperationException("Selected copy is not available.");
            var result = entries.ToArray();
            updated = result[index] with { UserVersion = version == null ? null : RequiredText(version) };
            result[index] = updated;
            return result;
        });
        return updated!;
    }
}

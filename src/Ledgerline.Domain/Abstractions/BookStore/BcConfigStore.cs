using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: BC setup (user posting window, dimensions and dimension rules, item unit of measure conversions, item variants). It used to live in the in-memory state of BcConfigService.
// Role centers (RoleCenters) are constant templates in code, not user data, and are not stored.

/// All the content of one book's BC setup (what is read out is a copy). Next* = the next id of each kind (not reused even after the largest one is deleted).
public sealed class BcConfigData
{
    public List<UserPostingSetup> UserSetups { get; set; } = [];
    /// Dimensions are in the order they were added.
    public List<DimensionDef> Dimensions { get; set; } = [];
    public List<DefaultDimensionRule> DefaultDimensions { get; set; } = [];
    public List<DimensionCombinationRule> DimensionCombinations { get; set; } = [];
    public List<ItemUom> ItemUoms { get; set; } = [];
    public List<ItemVariant> ItemVariants { get; set; } = [];
    public int NextDefaultDimId { get; set; } = 1;
    public int NextCombinationId { get; set; } = 1;
    public int NextUomId { get; set; } = 1;
    public int NextVariantId { get; set; } = 1;
}

/// The store of BC setup. Load returning null = this book has not been initialized yet (the caller puts in the seed, then Initialize).
/// Each write method writes only the few rows that changed, matching the changes in the caller's memory one to one.
public interface IBcConfigStore
{
    /// Triggered when a book's module data is replaced as a whole (copy, reset, restore from backup, delete); the argument is the book id: the caller must drop the settings of this book it has cached.
    event Action<int>? BookDataReplaced;

    BcConfigData? Load(int bookId);
    /// First initialization: write the whole seed in (if it has already been initialized nothing is done).
    void Initialize(int bookId, BcConfigData data);

    void PutUserSetup(int bookId, UserPostingSetup setup);
    void RemoveUserSetup(int bookId, UserId userId);

    /// Replace the dimensions and their dimension values entirely with the given ones (in the given order).
    void ReplaceDimensions(int bookId, IReadOnlyList<DimensionDef> dimensions);

    void PutDefaultDimension(int bookId, DefaultDimensionRule rule, int nextId);
    void RemoveDefaultDimension(int bookId, int id);

    void PutCombination(int bookId, DimensionCombinationRule rule, int nextId);
    void RemoveCombination(int bookId, int id);

    /// Write several units of measure at once (when the base unit is changed several rows of the same item change together).
    void PutItemUoms(int bookId, IReadOnlyList<ItemUom> uoms, int nextId);
    void RemoveItemUom(int bookId, int id);

    void PutItemVariant(int bookId, ItemVariant variant, int nextId);
    void RemoveItemVariant(int bookId, int id);
}

public sealed class InMemoryBcConfigStore : IBcConfigStore
{
    readonly object _lock = new();
    readonly Dictionary<int, BcConfigData> _books = new();

#pragma warning disable CS0067 // The in-memory mode has no "replace as a whole" operation, so the event never fires
    public event Action<int>? BookDataReplaced;
#pragma warning restore CS0067

    static BcConfigData Copy(BcConfigData d) => new()
    {
        UserSetups = d.UserSetups.Select(u => u.Clone()).ToList(),
        Dimensions = d.Dimensions.Select(x => x.Clone()).ToList(),
        DefaultDimensions = d.DefaultDimensions.Select(x => x.Clone()).ToList(),
        DimensionCombinations = d.DimensionCombinations.Select(x => x.Clone()).ToList(),
        ItemUoms = d.ItemUoms.Select(x => x.Clone()).ToList(),
        ItemVariants = d.ItemVariants.Select(x => x.Clone()).ToList(),
        NextDefaultDimId = d.NextDefaultDimId,
        NextCombinationId = d.NextCombinationId,
        NextUomId = d.NextUomId,
        NextVariantId = d.NextVariantId
    };

    BcConfigData? Of(int bookId) => _books.TryGetValue(bookId, out var d) ? d : null;

    public BcConfigData? Load(int bookId)
    {
        lock (_lock) return Of(bookId) is { } d ? Copy(d) : null;
    }

    public void Initialize(int bookId, BcConfigData data)
    {
        lock (_lock)
            if (!_books.ContainsKey(bookId)) _books[bookId] = Copy(data);
    }

    public void PutUserSetup(int bookId, UserPostingSetup setup)
    {
        lock (_lock)
        {
            if (Of(bookId) is not { } d) return;
            d.UserSetups.RemoveAll(u => u.UserId == setup.UserId);
            d.UserSetups.Add(setup.Clone());
        }
    }

    public void RemoveUserSetup(int bookId, UserId userId)
    {
        lock (_lock) Of(bookId)?.UserSetups.RemoveAll(u => u.UserId == userId);
    }

    public void ReplaceDimensions(int bookId, IReadOnlyList<DimensionDef> dimensions)
    {
        lock (_lock)
            if (Of(bookId) is { } d) d.Dimensions = dimensions.Select(x => x.Clone()).ToList();
    }

    public void PutDefaultDimension(int bookId, DefaultDimensionRule rule, int nextId)
    {
        lock (_lock)
        {
            if (Of(bookId) is not { } d) return;
            var i = d.DefaultDimensions.FindIndex(x => x.Id == rule.Id);
            if (i >= 0) d.DefaultDimensions[i] = rule.Clone(); else d.DefaultDimensions.Add(rule.Clone());
            d.NextDefaultDimId = nextId;
        }
    }

    public void RemoveDefaultDimension(int bookId, int id)
    {
        lock (_lock) Of(bookId)?.DefaultDimensions.RemoveAll(x => x.Id == id);
    }

    public void PutCombination(int bookId, DimensionCombinationRule rule, int nextId)
    {
        lock (_lock)
        {
            if (Of(bookId) is not { } d) return;
            var i = d.DimensionCombinations.FindIndex(x => x.Id == rule.Id);
            if (i >= 0) d.DimensionCombinations[i] = rule.Clone(); else d.DimensionCombinations.Add(rule.Clone());
            d.NextCombinationId = nextId;
        }
    }

    public void RemoveCombination(int bookId, int id)
    {
        lock (_lock) Of(bookId)?.DimensionCombinations.RemoveAll(x => x.Id == id);
    }

    public void PutItemUoms(int bookId, IReadOnlyList<ItemUom> uoms, int nextId)
    {
        lock (_lock)
        {
            if (Of(bookId) is not { } d) return;
            foreach (var u in uoms)
            {
                var i = d.ItemUoms.FindIndex(x => x.Id == u.Id);
                if (i >= 0) d.ItemUoms[i] = u.Clone(); else d.ItemUoms.Add(u.Clone());
            }
            d.NextUomId = nextId;
        }
    }

    public void RemoveItemUom(int bookId, int id)
    {
        lock (_lock) Of(bookId)?.ItemUoms.RemoveAll(x => x.Id == id);
    }

    public void PutItemVariant(int bookId, ItemVariant variant, int nextId)
    {
        lock (_lock)
        {
            if (Of(bookId) is not { } d) return;
            var i = d.ItemVariants.FindIndex(x => x.Id == variant.Id);
            if (i >= 0) d.ItemVariants[i] = variant.Clone(); else d.ItemVariants.Add(variant.Clone());
            d.NextVariantId = nextId;
        }
    }

    public void RemoveItemVariant(int bookId, int id)
    {
        lock (_lock) Of(bookId)?.ItemVariants.RemoveAll(x => x.Id == id);
    }
}

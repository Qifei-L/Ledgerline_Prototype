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

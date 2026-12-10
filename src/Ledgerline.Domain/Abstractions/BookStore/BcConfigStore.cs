using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions.BookStore;

// 账套库：BC 设置（用户过账窗口、维度和维度规则、商品计量单位换算、商品变体）。原来放在 BcConfigService 的内存状态里。
// 角色中心（RoleCenters）是代码里的常量模板，不是用户数据，不存。

/// 一个账套的 BC 设置全部内容（读出来的是副本）。Next* = 各类下一个 id（删了最大的以后也不回头用）。
public sealed class BcConfigData
{
    public List<UserPostingSetup> UserSetups { get; set; } = [];
    /// 维度按加入的先后。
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

/// BC 设置的存放处。Load 返回 null = 这个账套还没初始化过（由调用方放种子、再 Initialize）。
/// 写入的方法每次只写变了的那几条，和调用方内存里的改动一一对应。
public interface IBcConfigStore
{
    /// 账套的模块数据被整体换掉（复制、重置、从备份恢复、删除）时触发，参数是账套 id：调用方要丢掉自己缓存的这个账套的设置。
    event Action<int>? BookDataReplaced;

    BcConfigData? Load(int bookId);
    /// 第一次初始化：把种子整个写进去（已经初始化过就什么都不做）。
    void Initialize(int bookId, BcConfigData data);

    void PutUserSetup(int bookId, UserPostingSetup setup);
    void RemoveUserSetup(int bookId, UserId userId);

    /// 维度和它们的维度值整个换成给定的这些（按给的顺序）。
    void ReplaceDimensions(int bookId, IReadOnlyList<DimensionDef> dimensions);

    void PutDefaultDimension(int bookId, DefaultDimensionRule rule, int nextId);
    void RemoveDefaultDimension(int bookId, int id);

    void PutCombination(int bookId, DimensionCombinationRule rule, int nextId);
    void RemoveCombination(int bookId, int id);

    /// 一次写几条计量单位（改基本单位时同一个商品的几条一起变）。
    void PutItemUoms(int bookId, IReadOnlyList<ItemUom> uoms, int nextId);
    void RemoveItemUom(int bookId, int id);

    void PutItemVariant(int bookId, ItemVariant variant, int nextId);
    void RemoveItemVariant(int bookId, int id);
}

public sealed class InMemoryBcConfigStore : IBcConfigStore
{
    readonly object _lock = new();
    readonly Dictionary<int, BcConfigData> _books = new();

#pragma warning disable CS0067 // 内存模式没有"整体换掉"的操作，事件永远不触发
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

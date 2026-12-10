using Ledgerline.Domain.FixedAssets;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: fixed assets.

/// Repository port for Fixed Assets master cards, depreciation books, ledger entries, and insurance policies.
public interface IFixedAssetStore
{
    // Fixed Asset cards
    IReadOnlyList<FixedAsset> ListAssets(int bookId);
    FixedAsset? FindAssetById(int bookId, int assetId);
    FixedAsset? FindAssetByCode(int bookId, string code);
    bool AssetCodeExists(int bookId, string code, int excludeAssetId = 0);
    FixedAsset AddAsset(FixedAsset asset);
    FixedAsset UpdateAsset(FixedAsset asset);
    FixedAsset RenameAssetCode(int bookId, int assetId, string newCode);

    // Depreciation book definitions
    IReadOnlyList<FaBookDefinition> ListBookDefinitions(int bookId);
    FaBookDefinition? FindBookDefinition(int bookId, string code);
    FaBookDefinition UpsertBookDefinition(FaBookDefinition definition);

    // Asset depreciation books
    IReadOnlyList<FaAssetBook> ListAssetBooks(int bookId, int? assetId = null, string? bookCode = null);
    FaAssetBook? FindAssetBook(int assetId, string bookCode);
    FaAssetBook UpsertAssetBook(FaAssetBook assetBook);

    // FA ledger entries
    IReadOnlyList<FaLedgerEntry> ListLedgerEntries(int bookId, int? assetId = null, string? bookCode = null);
    FaLedgerEntry AddLedgerEntry(FaLedgerEntry entry);
    FaLedgerEntry UpdateLedgerEntry(FaLedgerEntry entry);

    // Insurance policies
    IReadOnlyList<FaInsurancePolicy> ListInsurancePolicies(int bookId);
    FaInsurancePolicy? FindInsurancePolicy(int bookId, int policyId);
    bool InsurancePolicyNoExists(int bookId, string policyNo, int excludePolicyId = 0);
    FaInsurancePolicy AddInsurancePolicy(FaInsurancePolicy policy);
    FaInsurancePolicy UpdateInsurancePolicy(FaInsurancePolicy policy);
}

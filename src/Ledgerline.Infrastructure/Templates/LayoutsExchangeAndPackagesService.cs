using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Infrastructure.Templates;

/// RapidStart Configuration Package service: exports a book's master configuration
/// (Accounts, Taxes, FiscalPositions, PaymentTerms, Locations) and idempotently applies it to any target book with dry-run support.
public sealed class RapidStartConfigPackageService(
    MultiBookManager books,
    AccessControlService access) : IConfigPackageService
{
    public ConfigPackageSnapshot ExportBookPackage(int actorUserId, int bookId, string packageCode, string name)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsRead);

        var rec = books.FindRecord(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var code = string.IsNullOrWhiteSpace(packageCode)
            ? $"PKG-{rec.Code}"
            : packageCode.Trim().ToUpperInvariant();
        var pkgName = string.IsNullOrWhiteSpace(name)
            ? $"{rec.Name} 配置包"
            : name.Trim();

        var gl = books.GetLiveBook(bookId);
        ConfigPackageSnapshot snapshot;
        lock (gl)
        {
            var accounts = gl.M.Accounts.Select(a => new Account
            {
                Id = a.Id,
                Code = a.Code,
                Name = a.Name
            }).ToList();

            var taxes = gl.M.Taxes.Select(t => new Tax
            {
                Id = t.Id,
                Code = t.Code,
                Name = t.Name,
                Scope = t.Scope,
                Category = t.Category,
                AmountType = t.AmountType,
                Rate = t.Rate,
                PriceIncluded = t.PriceIncluded,
                IncludeBaseAmount = t.IncludeBaseAmount,
                Sequence = t.Sequence,
                Trigger = t.Trigger,
                UnrealizedSalesAccountId = t.UnrealizedSalesAccountId,
                UnrealizedPurchAccountId = t.UnrealizedPurchAccountId,
                TaxPaymentForm = t.TaxPaymentForm,
                ReturnForm = t.ReturnForm,
                RevenueType = t.RevenueType,
                Repartition = t.Repartition.Select(r => new TaxRep
                {
                    Use = r.Use,
                    Doc = r.Doc,
                    Percent = r.Percent,
                    AccountId = r.AccountId,
                    NonDeductible = r.NonDeductible,
                    Unrealized = r.Unrealized,
                    Tags = r.Tags.ToList()
                }).ToList(),
                Clause = t.Clause,
                Blocked = t.Blocked
            }).ToList();

            var fiscalPositions = gl.M.FiscalPositions.Select(fp => new FiscalPosition
            {
                Id = fp.Id,
                Code = fp.Code,
                Name = fp.Name,
                Description = fp.Description,
                TaxMaps = fp.TaxMaps.Select(m => new FiscalPositionTaxMap
                {
                    SourceTaxId = m.SourceTaxId,
                    SourceCategory = m.SourceCategory,
                    DestTaxId = m.DestTaxId
                }).ToList()
            }).ToList();

            var paymentTerms = gl.M.PaymentTermsList.Select(p => new PaymentTerms
            {
                Id = p.Id,
                Code = p.Code,
                Description = p.Description,
                DueDateCalc = p.DueDateCalc,
                DiscountDateCalc = p.DiscountDateCalc,
                DiscountPct = p.DiscountPct
            }).ToList();

            var locations = gl.M.Locations.Select(l => new Location
            {
                Id = l.Id,
                Code = l.Code,
                Name = l.Name
            }).ToList();

            snapshot = new ConfigPackageSnapshot(
                PackageCode: code,
                Name: pkgName,
                Country: gl.M.Company.Country,
                Currency: gl.M.Company.Currency,
                ExportedAtUtc: DateTime.UtcNow,
                Accounts: accounts,
                Taxes: taxes,
                FiscalPositions: fiscalPositions,
                PaymentTerms: paymentTerms,
                Locations: locations);
        }

        access.Log(actor, bookId, "config_package.exported", code,
            $"导出配置包 {code}（科目 {snapshot.Accounts.Count}、税种 {snapshot.Taxes.Count}、税务映射 {snapshot.FiscalPositions.Count}、付款条件 {snapshot.PaymentTerms.Count}、仓库 {snapshot.Locations.Count}）",
            true, null);

        return snapshot;
    }

    public ConfigPackageApplyResult ApplyPackage(int actorUserId, int bookId, ConfigPackageSnapshot pkg, bool dryRun = false)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.SettingsManage);

        var rec = books.FindRecord(bookId)
            ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");

        if (pkg == null)
            throw new ArgumentException("配置包内容不能为空");

        var pkgCode = string.IsNullOrWhiteSpace(pkg.PackageCode) ? "UNNAMED" : pkg.PackageCode.Trim();
        var pkgName = string.IsNullOrWhiteSpace(pkg.Name) ? pkgCode : pkg.Name.Trim();

        int accAdded = 0, accSkipped = 0;
        int taxAdded = 0, taxSkipped = 0;
        int fpAdded = 0, fpSkipped = 0;
        int ptAdded = 0, ptSkipped = 0;
        int locAdded = 0, locSkipped = 0;
        var details = new List<string>();

        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            var pkgAccounts = pkg.Accounts ?? [];
            var pkgTaxes = pkg.Taxes ?? [];
            var pkgFiscalPositions = pkg.FiscalPositions ?? [];
            var pkgPaymentTerms = pkg.PaymentTerms ?? [];
            var pkgLocations = pkg.Locations ?? [];

            // Source ID -> Code lookup maps for safe cross-book FK remapping
            var pkgAccCodeById = new Dictionary<int, string>();
            foreach (var a in pkgAccounts)
            {
                if (a.Id != 0 && !string.IsNullOrWhiteSpace(a.Code))
                    pkgAccCodeById[a.Id] = a.Code.Trim();
            }

            var pkgTaxCodeById = new Dictionary<int, string>();
            foreach (var t in pkgTaxes)
            {
                if (t.Id != 0 && !string.IsNullOrWhiteSpace(t.Code))
                    pkgTaxCodeById[t.Id] = t.Code.Trim();
            }

            // 1. Accounts (idempotent by Code)
            var existingAccByCode = gl.M.Accounts
                .GroupBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            foreach (var a in pkgAccounts)
            {
                var code = a.Code?.Trim() ?? "";
                var name = string.IsNullOrWhiteSpace(a.Name) ? code : a.Name.Trim();
                if (code == "") continue;

                if (existingAccByCode.ContainsKey(code))
                {
                    accSkipped++;
                    continue;
                }

                accAdded++;
                AddDetail(details, $"[Account] {(dryRun ? "WOULD ADD" : "ADDED")} {code} {name}");
                if (!dryRun)
                {
                    var created = GlOps.AddAccount(gl.M, new AccountReq(code, name));
                    existingAccByCode[created.Code] = created.Id;
                }
                else
                {
                    existingAccByCode[code] = -1;
                }
            }

            // 2. Locations (idempotent by Code or Name)
            var existingLocCodes = gl.M.Locations.Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var existingLocNames = gl.M.Locations.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var l in pkgLocations)
            {
                var name = l.Name?.Trim() ?? "";
                var code = string.IsNullOrWhiteSpace(l.Code) ? name : l.Code.Trim();
                if (name == "" && code == "") continue;
                if (name == "") name = code;

                if (existingLocCodes.Contains(code) || existingLocNames.Contains(name))
                {
                    locSkipped++;
                    continue;
                }

                locAdded++;
                AddDetail(details, $"[Location] {(dryRun ? "WOULD ADD" : "ADDED")} {code} {name}");
                if (!dryRun)
                {
                    var created = GlOps.AddLocation(gl.M, new LocationReq(name, code));
                    existingLocCodes.Add(created.Code);
                    existingLocNames.Add(created.Name);
                }
                else
                {
                    existingLocCodes.Add(code);
                    existingLocNames.Add(name);
                }
            }

            // 3. Payment Terms (idempotent by Code)
            var existingPtCodes = gl.M.PaymentTermsList.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var p in pkgPaymentTerms)
            {
                var code = p.Code?.Trim() ?? "";
                if (code == "") continue;

                if (existingPtCodes.Contains(code))
                {
                    ptSkipped++;
                    continue;
                }

                ptAdded++;
                AddDetail(details, $"[PaymentTerms] {(dryRun ? "WOULD ADD" : "ADDED")} {code} ({p.DueDateCalc})");
                if (!dryRun)
                {
                    FinanceOps.PutPaymentTerms(gl.M, code, new PaymentTermsReq(
                        p.Description,
                        p.DueDateCalc,
                        p.DiscountDateCalc,
                        p.DiscountPct));
                }
                existingPtCodes.Add(code);
            }

            // Helper to remap a source AccountId to the target book's AccountId via Code
            int RemapAccountId(int sourceAccountId)
            {
                if (sourceAccountId == 0) return 0;
                if (pkgAccCodeById.TryGetValue(sourceAccountId, out var accCode) &&
                    existingAccByCode.TryGetValue(accCode, out var targetId) &&
                    targetId > 0)
                {
                    return targetId;
                }
                // Fall back to direct ID only if code matches or same ID exists
                return gl.M.Acc(sourceAccountId)?.Id ?? 0;
            }

            // 4. Taxes (idempotent by Code, remapping account IDs)
            var existingTaxByCode = gl.M.Taxes
                .GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            foreach (var t in pkgTaxes)
            {
                var code = t.Code?.Trim() ?? "";
                if (code == "") continue;

                if (existingTaxByCode.ContainsKey(code))
                {
                    taxSkipped++;
                    continue;
                }

                taxAdded++;
                AddDetail(details, $"[Tax] {(dryRun ? "WOULD ADD" : "ADDED")} {code} {t.Name} ({t.Rate * 100m:0.##}%)");
                if (!dryRun)
                {
                    var cloned = new Tax
                    {
                        Id = gl.M.NextId(),
                        Code = code,
                        Name = string.IsNullOrWhiteSpace(t.Name) ? code : t.Name.Trim(),
                        Scope = t.Scope,
                        Category = t.Category,
                        AmountType = t.AmountType,
                        Rate = t.Rate,
                        PriceIncluded = t.PriceIncluded,
                        IncludeBaseAmount = t.IncludeBaseAmount,
                        Sequence = t.Sequence,
                        Trigger = t.Trigger,
                        UnrealizedSalesAccountId = RemapAccountId(t.UnrealizedSalesAccountId),
                        UnrealizedPurchAccountId = RemapAccountId(t.UnrealizedPurchAccountId),
                        TaxPaymentForm = t.TaxPaymentForm ?? "",
                        ReturnForm = t.ReturnForm ?? "",
                        RevenueType = t.RevenueType ?? "",
                        Repartition = (t.Repartition ?? []).Select(r => new TaxRep
                        {
                            Use = r.Use,
                            Doc = r.Doc,
                            Percent = r.Percent,
                            AccountId = RemapAccountId(r.AccountId),
                            NonDeductible = r.NonDeductible,
                            Unrealized = r.Unrealized,
                            Tags = r.Tags?.ToList() ?? []
                        }).ToList(),
                        Clause = t.Clause ?? "",
                        Blocked = t.Blocked
                    };
                    gl.M.Taxes.Add(cloned);
                    gl.M.Log("税种", cloned.Code, "配置包导入", null, pkgCode, "新增");
                    existingTaxByCode[cloned.Code] = cloned.Id;
                }
                else
                {
                    existingTaxByCode[code] = -1;
                }
            }

            // Helper to remap a source TaxId to the target book's TaxId via Code
            int RemapTaxId(int sourceTaxId)
            {
                if (sourceTaxId == 0) return 0;
                if (pkgTaxCodeById.TryGetValue(sourceTaxId, out var taxCode) &&
                    existingTaxByCode.TryGetValue(taxCode, out var targetId) &&
                    targetId > 0)
                {
                    return targetId;
                }
                return gl.M.Tax(sourceTaxId)?.Id ?? 0;
            }

            // 5. Fiscal Positions (idempotent by Code, remapping tax IDs)
            var existingFpCodes = gl.M.FiscalPositions.Select(f => f.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var fp in pkgFiscalPositions)
            {
                var code = fp.Code?.Trim() ?? "";
                if (code == "") continue;

                if (existingFpCodes.Contains(code))
                {
                    fpSkipped++;
                    continue;
                }

                fpAdded++;
                AddDetail(details, $"[FiscalPosition] {(dryRun ? "WOULD ADD" : "ADDED")} {code} {fp.Name}");
                if (!dryRun)
                {
                    var cloned = new FiscalPosition
                    {
                        Id = gl.M.NextId(),
                        Code = code,
                        Name = string.IsNullOrWhiteSpace(fp.Name) ? code : fp.Name.Trim(),
                        Description = fp.Description ?? "",
                        TaxMaps = (fp.TaxMaps ?? []).Select(m => new FiscalPositionTaxMap
                        {
                            SourceTaxId = m.SourceTaxId == 0 ? 0 : RemapTaxId(m.SourceTaxId),
                            SourceCategory = m.SourceCategory,
                            DestTaxId = m.DestTaxId is int did ? (RemapTaxId(did) is > 0 and var mapped ? (int?)mapped : null) : null
                        }).ToList()
                    };
                    gl.M.FiscalPositions.Add(cloned);
                    gl.M.Log("税务映射规则", cloned.Code, "配置包导入", null, pkgCode, "新增");
                }
                existingFpCodes.Add(code);
            }

            var totalAdded = accAdded + taxAdded + fpAdded + ptAdded + locAdded;
            if (!dryRun && totalAdded > 0)
            {
                gl.M.EnsureIds();
                gl.Save();
            }
        }

        if (!dryRun)
        {
            access.Log(actor, bookId, "config_package.applied", pkgCode,
                $"应用配置包 {pkgCode} 至账套 {rec.Code}：科目 +{accAdded}，税种 +{taxAdded}，税务映射 +{fpAdded}，付款条件 +{ptAdded}，仓库 +{locAdded}",
                true, null);
        }

        return new ConfigPackageApplyResult(
            BookId: rec.Id,
            BookCode: rec.Code,
            PackageCode: pkgCode,
            PackageName: pkgName,
            DryRun: dryRun,
            AccountsAdded: accAdded,
            AccountsSkipped: accSkipped,
            TaxesAdded: taxAdded,
            TaxesSkipped: taxSkipped,
            FiscalPositionsAdded: fpAdded,
            FiscalPositionsSkipped: fpSkipped,
            PaymentTermsAdded: ptAdded,
            PaymentTermsSkipped: ptSkipped,
            LocationsAdded: locAdded,
            LocationsSkipped: locSkipped,
            Details: details,
            AppliedAtUtc: DateTime.UtcNow);
    }

    static void AddDetail(List<string> details, string line)
    {
        if (details.Count < 200)
            details.Add(line);
    }
}

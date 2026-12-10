using System.Collections;
using System.Globalization;
using System.Text.Json;
using Ledgerline.Application.Files;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Query;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Query;

/// Generic, strongly-typed in-memory query engine for the Unified Table Query Protocol.
/// Supports case-insensitive search across all values, typed filtering (decimal/int/DateTime/bool/string),
/// multi-column sorting, and clamped pagination (Page >= 1, PageSize 1..200).
public static class TableQueryEngine
{
    public const int MinPageSize = 1;
    public const int MaxPageSize = 200;

    public static TableQueryResult<Dictionary<string, object?>> Execute(
        IEnumerable<Dictionary<string, object?>> rows,
        TableQueryReq? req)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var query = req ?? new TableQueryReq();

        IEnumerable<Dictionary<string, object?>> pipeline = rows;

        // 1. Full-row case-insensitive search (supports multi-token whitespace queries)
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var tokens = query.Search
                .Trim()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (tokens.Length > 0)
            {
                pipeline = pipeline.Where(row => MatchesSearch(row, tokens));
            }
        }

        // 2. Typed field filters
        if (query.Filters is { Count: > 0 })
        {
            var activeFilters = query.Filters
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.Field))
                .ToList();

            foreach (var filter in activeFilters)
            {
                var captured = filter;
                pipeline = pipeline.Where(row => MatchesFilter(row, captured));
            }
        }

        // 3. Multi-column typed sorting
        if (query.Sorts is { Count: > 0 })
        {
            IOrderedEnumerable<Dictionary<string, object?>>? ordered = null;
            foreach (var sort in query.Sorts)
            {
                if (sort == null || string.IsNullOrWhiteSpace(sort.Field)) continue;
                var field = sort.Field.Trim();

                if (ordered == null)
                {
                    ordered = sort.Desc
                        ? pipeline.OrderByDescending(row => GetFieldValue(row, field), TypedValueComparer.Instance)
                        : pipeline.OrderBy(row => GetFieldValue(row, field), TypedValueComparer.Instance);
                }
                else
                {
                    ordered = sort.Desc
                        ? ordered.ThenByDescending(row => GetFieldValue(row, field), TypedValueComparer.Instance)
                        : ordered.ThenBy(row => GetFieldValue(row, field), TypedValueComparer.Instance);
                }
            }

            if (ordered != null)
                pipeline = ordered;
        }

        // 4. Materialize & clamp pagination
        var matched = pipeline.ToList();
        var totalCount = matched.Count;
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, MinPageSize, MaxPageSize);
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

        var items = matched
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new TableQueryResult<Dictionary<string, object?>>(
            items,
            totalCount,
            page,
            pageSize,
            totalPages);
    }

    static bool MatchesSearch(Dictionary<string, object?> row, string[] tokens)
    {
        if (row.Count == 0) return false;

        foreach (var token in tokens)
        {
            var tokenMatched = false;
            foreach (var val in row.Values)
            {
                if (val == null) continue;
                var text = FormatValue(val);
                if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    tokenMatched = true;
                    break;
                }
            }

            if (!tokenMatched) return false;
        }

        return true;
    }

    static bool MatchesFilter(Dictionary<string, object?> row, TableFilter filter)
    {
        var raw = GetFieldValue(row, filter.Field.Trim());
        var target = filter.Value ?? "";

        return filter.Op switch
        {
            TableFilterOp.Eq => EqualsTyped(raw, target),
            TableFilterOp.Neq => !EqualsTyped(raw, target),
            TableFilterOp.Contains => raw != null && FormatValue(raw).Contains(target, StringComparison.OrdinalIgnoreCase),
            TableFilterOp.StartsWith => raw != null && FormatValue(raw).StartsWith(target, StringComparison.OrdinalIgnoreCase),
            TableFilterOp.Gt => CompareTyped(raw, target, out var cmp) && cmp > 0,
            TableFilterOp.Gte => CompareTyped(raw, target, out var cmp) && cmp >= 0,
            TableFilterOp.Lt => CompareTyped(raw, target, out var cmp) && cmp < 0,
            TableFilterOp.Lte => CompareTyped(raw, target, out var cmp) && cmp <= 0,
            TableFilterOp.In => MatchesIn(raw, target),
            _ => false
        };
    }

    static bool MatchesIn(object? raw, string target)
    {
        if (string.IsNullOrEmpty(target))
            return raw == null || string.IsNullOrEmpty(FormatValue(raw));

        var parts = target.Split([',', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (EqualsTyped(raw, part))
                return true;
        }
        return false;
    }

    static object? GetFieldValue(Dictionary<string, object?> row, string field)
    {
        if (row.TryGetValue(field, out var exact))
            return UnwrapValue(exact);

        foreach (var kv in row)
        {
            if (kv.Key.Equals(field, StringComparison.OrdinalIgnoreCase))
                return UnwrapValue(kv.Value);
        }

        return null;
    }

    static object? UnwrapValue(object? val)
    {
        if (val is not JsonElement je) return val;

        return je.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => je.TryGetDecimal(out var dec) ? dec : je.GetDouble(),
            JsonValueKind.String => je.GetString(),
            _ => je.ToString()
        };
    }

    static bool EqualsTyped(object? raw, string target)
    {
        if (raw == null)
            return string.IsNullOrEmpty(target) || target.Equals("null", StringComparison.OrdinalIgnoreCase);

        if (raw is bool b)
            return TryParseBool(target, out var tb) && b == tb;

        if (TryAsDecimal(raw, out var leftDec))
            return decimal.TryParse(target.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rightDec)
                   && leftDec == rightDec;

        if (TryAsDateTime(raw, out var leftDt))
        {
            if (!TryParseDateTime(target, out var rightDt, out var dateOnly))
                return false;
            return dateOnly ? leftDt.Date == rightDt.Date : leftDt == rightDt;
        }

        return string.Equals(FormatValue(raw), target.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    static bool CompareTyped(object? raw, string target, out int result)
    {
        result = 0;
        if (raw == null) return false;

        if (raw is bool b)
        {
            if (!TryParseBool(target, out var tb)) return false;
            result = b.CompareTo(tb);
            return true;
        }

        if (TryAsDecimal(raw, out var leftDec))
        {
            if (!decimal.TryParse(target.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rightDec))
                return false;
            result = decimal.Compare(leftDec, rightDec);
            return true;
        }

        if (TryAsDateTime(raw, out var leftDt))
        {
            if (!TryParseDateTime(target, out var rightDt, out var dateOnly))
                return false;
            result = dateOnly
                ? DateTime.Compare(leftDt.Date, rightDt.Date)
                : DateTime.Compare(leftDt, rightDt);
            return true;
        }

        result = StringComparer.OrdinalIgnoreCase.Compare(FormatValue(raw), target.Trim());
        return true;
    }

    static bool TryAsDecimal(object? value, out decimal result)
    {
        switch (value)
        {
            case decimal d:
                result = d;
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case short s:
                result = s;
                return true;
            case byte b:
                result = b;
                return true;
            case uint ui:
                result = ui;
                return true;
            case ulong ul:
                result = ul;
                return true;
            case ushort us:
                result = us;
                return true;
            case sbyte sb:
                result = sb;
                return true;
            case double dbl when !double.IsNaN(dbl) && !double.IsInfinity(dbl):
                result = Convert.ToDecimal(dbl, CultureInfo.InvariantCulture);
                return true;
            case float flt when !float.IsNaN(flt) && !float.IsInfinity(flt):
                result = Convert.ToDecimal(flt, CultureInfo.InvariantCulture);
                return true;
            default:
                result = 0m;
                return false;
        }
    }

    static bool TryAsDateTime(object? value, out DateTime result)
    {
        switch (value)
        {
            case DateTime dt:
                result = dt;
                return true;
            case DateTimeOffset dto:
                result = dto.UtcDateTime;
                return true;
            case DateOnly d:
                result = d.ToDateTime(TimeOnly.MinValue);
                return true;
            default:
                result = default;
                return false;
        }
    }

    static bool TryParseDateTime(string raw, out DateTime result, out bool dateOnly)
    {
        var trimmed = raw.Trim();
        dateOnly = !trimmed.Contains(':') && !trimmed.Contains('T', StringComparison.OrdinalIgnoreCase);

        if (DateTime.TryParseExact(
            trimmed,
            ["yyyy-MM-dd", "yyyy/MM/dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "O"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal,
            out result))
        {
            return true;
        }

        return DateTime.TryParse(
            trimmed,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AdjustToUniversal,
            out result);
    }

    static bool TryParseBool(string raw, out bool result)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "true" or "1" or "yes" or "y":
                result = true;
                return true;
            case "false" or "0" or "no" or "n":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    internal static string FormatValue(object? value) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero
            ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal dec => dec.ToString(CultureInfo.InvariantCulture),
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable seq => string.Join(", ", seq.Cast<object?>().Select(FormatValue)),
        _ => value.ToString() ?? ""
    };

    sealed class TypedValueComparer : IComparer<object?>
    {
        public static readonly TypedValueComparer Instance = new();

        public int Compare(object? x, object? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            if (TryAsDecimal(x, out var dx) && TryAsDecimal(y, out var dy))
                return decimal.Compare(dx, dy);

            if (TryAsDateTime(x, out var tx) && TryAsDateTime(y, out var ty))
                return DateTime.Compare(tx, ty);

            if (x is bool bx && y is bool by)
                return bx.CompareTo(by);

            return StringComparer.OrdinalIgnoreCase.Compare(FormatValue(x), FormatValue(y));
        }
    }
}

/// Executes Unified Table Query requests across live datasets of any accounting book.
public sealed class DatasetQueryService(
    MultiBookManager books,
    FixedAssetService fixedAssets,
    FileCenterService files,
    AccessControlService access,
    BookCommandExecutor exec)
{
    static readonly IReadOnlyList<TableDatasetInfo> Catalog =
    [
        new("accounts", "总账科目表 (Chart of Accounts)", Permissions.GlRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "科目代码", TableFieldKind.Code),
            new("name", "科目名称", TableFieldKind.Text),
            new("debit", "借方发生额", TableFieldKind.Money),
            new("credit", "贷方发生额", TableFieldKind.Money),
            new("balance", "期末余额", TableFieldKind.Money)
        ]),
        new("entries", "总账分录 (G/L Entries)", Permissions.GlRead,
        [
            new("no", "分录号", TableFieldKind.Integer),
            new("date", "过账日期", TableFieldKind.Date),
            new("docId", "单据ID", TableFieldKind.Integer),
            new("docNo", "单据号", TableFieldKind.Code),
            new("accountId", "科目ID", TableFieldKind.Integer),
            new("accountCode", "科目代码", TableFieldKind.Code),
            new("accountName", "科目名称", TableFieldKind.Text),
            new("debit", "借方", TableFieldKind.Money),
            new("credit", "贷方", TableFieldKind.Money),
            new("net", "净额", TableFieldKind.Money),
            new("contactId", "往来ID", TableFieldKind.Integer),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("memo", "摘要", TableFieldKind.Text),
            new("dept", "部门", TableFieldKind.Code),
            new("project", "项目", TableFieldKind.Code),
            new("sourceCode", "来源代码", TableFieldKind.Code),
            new("transactionNo", "交易号", TableFieldKind.Integer),
            new("registerNo", "登记簿号", TableFieldKind.Integer),
            new("reversed", "已冲销", TableFieldKind.Boolean),
            new("closing", "年结分录", TableFieldKind.Boolean)
        ]),
        new("documents", "业务单据与凭证 (Documents)", Permissions.GlRead,
        [
            new("id", "单据ID", TableFieldKind.Integer),
            new("no", "单据号", TableFieldKind.Code),
            new("kind", "单据类型", TableFieldKind.Option),
            new("kindLabel", "单据名称", TableFieldKind.Text),
            new("date", "过账日期", TableFieldKind.Date),
            new("dueDate", "到期日", TableFieldKind.Date),
            new("contactId", "往来ID", TableFieldKind.Integer),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("extDocNo", "外部单据号", TableFieldKind.Code),
            new("currency", "币种", TableFieldKind.Code),
            new("rate", "汇率", TableFieldKind.UnitAmount),
            new("lineCount", "行数", TableFieldKind.Integer),
            new("totalAmount", "金额", TableFieldKind.Money),
            new("posted", "已过账", TableFieldKind.Boolean),
            new("correction", "红字更正", TableFieldKind.Boolean),
            new("origin", "来源", TableFieldKind.Text),
            new("dept", "部门", TableFieldKind.Code),
            new("project", "项目", TableFieldKind.Code),
            new("registerNo", "登记簿号", TableFieldKind.Integer)
        ]),
        new("contacts", "往来单位 (Customers & Vendors)", Permissions.ArRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "往来代码", TableFieldKind.Code),
            new("name", "名称", TableFieldKind.Text),
            new("isCustomer", "客户", TableFieldKind.Boolean),
            new("isVendor", "供应商", TableFieldKind.Boolean),
            new("role", "角色", TableFieldKind.Option),
            new("vatRegNo", "税号", TableFieldKind.Code),
            new("country", "国家", TableFieldKind.Code),
            new("city", "城市", TableFieldKind.Text),
            new("currency", "默认币种", TableFieldKind.Code),
            new("paymentTerms", "付款条件", TableFieldKind.Code),
            new("creditLimit", "信用额度", TableFieldKind.Money),
            new("phone", "电话", TableFieldKind.Text),
            new("email", "邮箱", TableFieldKind.Text),
            new("fiscalPosition", "税务映射规则", TableFieldKind.Code)
        ]),
        new("items", "商品主数据 (Items)", Permissions.InventoryRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "商品编号", TableFieldKind.Code),
            new("name", "商品名称", TableFieldKind.Text),
            new("type", "类型", TableFieldKind.Option),
            new("unit", "计量单位", TableFieldKind.Code),
            new("category", "类别", TableFieldKind.Code),
            new("costing", "计价方法", TableFieldKind.Option),
            new("tracking", "追踪方式", TableFieldKind.Option),
            new("unitPrice", "单价", TableFieldKind.UnitAmount),
            new("standardCost", "标准成本", TableFieldKind.UnitAmount),
            new("qtyOnHand", "结存数量", TableFieldKind.Quantity),
            new("inventoryValue", "存货价值", TableFieldKind.Money),
            new("blocked", "已冻结", TableFieldKind.Boolean)
        ]),
        new("taxes", "税种配置 (Taxes)", Permissions.TaxRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "税码", TableFieldKind.Code),
            new("name", "税种名称", TableFieldKind.Text),
            new("category", "税种分类", TableFieldKind.Option),
            new("scope", "适用范围", TableFieldKind.Option),
            new("amountType", "计税方式", TableFieldKind.Option),
            new("rate", "税率/定额", TableFieldKind.Percent),
            new("priceIncluded", "含税价", TableFieldKind.Boolean),
            new("compound", "税上加税", TableFieldKind.Boolean),
            new("trigger", "实现时机", TableFieldKind.Option),
            new("returnForm", "申报表", TableFieldKind.Code),
            new("sequence", "排序", TableFieldKind.Integer),
            new("blocked", "已冻结", TableFieldKind.Boolean)
        ]),
        new("fiscal-positions", "税务映射规则 (Fiscal Positions)", Permissions.TaxRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "规则代码", TableFieldKind.Code),
            new("name", "规则名称", TableFieldKind.Text),
            new("description", "说明", TableFieldKind.Text),
            new("ruleCount", "映射条数", TableFieldKind.Integer)
        ]),
        new("vat-entries", "增值税分录 (VAT Entries)", Permissions.TaxRead,
        [
            new("no", "分录号", TableFieldKind.Integer),
            new("postingDate", "过账日期", TableFieldKind.Date),
            new("vatDate", "税务日期", TableFieldKind.Date),
            new("docNo", "单据号", TableFieldKind.Code),
            new("docType", "单据类型", TableFieldKind.Text),
            new("type", "销/进项", TableFieldKind.Option),
            new("taxId", "税种ID", TableFieldKind.Integer),
            new("taxCode", "税码", TableFieldKind.Code),
            new("taxName", "税种名称", TableFieldKind.Text),
            new("base", "计税基数", TableFieldKind.Money),
            new("amount", "税额", TableFieldKind.Money),
            new("nonDeductible", "不可抵扣税额", TableFieldKind.Money),
            new("contactId", "往来ID", TableFieldKind.Integer),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("vatRegNo", "税号", TableFieldKind.Code),
            new("tags", "报表标签", TableFieldKind.Text),
            new("unrealized", "待实现", TableFieldKind.Boolean),
            new("closed", "已结算", TableFieldKind.Boolean),
            new("reversed", "已冲销", TableFieldKind.Boolean)
        ]),
        new("wht-entries", "预扣税分录 (WHT Entries)", Permissions.TaxRead,
        [
            new("no", "分录号", TableFieldKind.Integer),
            new("date", "过账日期", TableFieldKind.Date),
            new("docNo", "单据号", TableFieldKind.Code),
            new("invoiceNo", "发票号", TableFieldKind.Code),
            new("type", "代扣方向", TableFieldKind.Option),
            new("contactId", "往来ID", TableFieldKind.Integer),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("vatRegNo", "税号", TableFieldKind.Code),
            new("taxCode", "税码", TableFieldKind.Code),
            new("returnForm", "申报表", TableFieldKind.Code),
            new("revenueType", "所得类型", TableFieldKind.Text),
            new("base", "基数", TableFieldKind.Money),
            new("percent", "预扣率%", TableFieldKind.Percent),
            new("amount", "预扣税额", TableFieldKind.Money),
            new("certificateNo", "扣缴凭证号", TableFieldKind.Code)
        ]),
        new("cv-entries", "往来分类账分录 (AR/AP Ledger Entries)", Permissions.ArRead,
        [
            new("no", "分录号", TableFieldKind.Integer),
            new("side", "往来方向", TableFieldKind.Option),
            new("contactId", "往来ID", TableFieldKind.Integer),
            new("contactCode", "往来代码", TableFieldKind.Code),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("date", "过账日期", TableFieldKind.Date),
            new("dueDate", "到期日", TableFieldKind.Date),
            new("docType", "凭证类型", TableFieldKind.Option),
            new("docNo", "单据号", TableFieldKind.Code),
            new("extDocNo", "外部单据号", TableFieldKind.Code),
            new("description", "说明", TableFieldKind.Text),
            new("currency", "币种", TableFieldKind.Code),
            new("amount", "原币金额", TableFieldKind.Money),
            new("amountLcy", "本位币金额", TableFieldKind.Money),
            new("remaining", "原币未清", TableFieldKind.Money),
            new("remainingLcy", "本位币未清", TableFieldKind.Money),
            new("open", "未结清", TableFieldKind.Boolean),
            new("reversed", "已冲销", TableFieldKind.Boolean)
        ]),
        new("bank-accounts", "银行账户 (Bank Accounts)", Permissions.BankRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "银行代码", TableFieldKind.Code),
            new("name", "银行名称", TableFieldKind.Text),
            new("bankAccountNo", "银行账号", TableFieldKind.Code),
            new("currency", "币种", TableFieldKind.Code),
            new("postingGroup", "过账组", TableFieldKind.Code),
            new("glAccountCode", "总账科目", TableFieldKind.Code),
            new("balance", "原币余额", TableFieldKind.Money),
            new("balanceLcy", "本位币余额", TableFieldKind.Money),
            new("lastStatementNo", "上次对账单号", TableFieldKind.Code),
            new("balanceLastStatement", "上次对账余额", TableFieldKind.Money)
        ]),
        new("bank-entries", "银行流水分类账 (Bank Ledger Entries)", Permissions.BankRead,
        [
            new("no", "分录号", TableFieldKind.Integer),
            new("bankAccountId", "银行账户ID", TableFieldKind.Integer),
            new("bankCode", "银行代码", TableFieldKind.Code),
            new("date", "交易日期", TableFieldKind.Date),
            new("docType", "凭证类型", TableFieldKind.Text),
            new("docNo", "单据号", TableFieldKind.Code),
            new("description", "摘要", TableFieldKind.Text),
            new("currency", "币种", TableFieldKind.Code),
            new("amount", "原币金额", TableFieldKind.Money),
            new("amountLcy", "本位币金额", TableFieldKind.Money),
            new("open", "未对账", TableFieldKind.Boolean),
            new("statementStatus", "对账状态", TableFieldKind.Option),
            new("statementNo", "对账单号", TableFieldKind.Code),
            new("contactName", "往来单位", TableFieldKind.Text),
            new("reversed", "已冲销", TableFieldKind.Boolean)
        ]),
        new("fixed-assets", "固定资产卡片 (Fixed Assets)", Permissions.GlRead,
        [
            new("id", "系统ID", TableFieldKind.Integer),
            new("code", "资产编号", TableFieldKind.Code),
            new("name", "资产名称", TableFieldKind.Text),
            new("classCode", "资产大类", TableFieldKind.Code),
            new("subclassCode", "资产小类", TableFieldKind.Code),
            new("locationCode", "存放地点", TableFieldKind.Code),
            new("serialNo", "序列号", TableFieldKind.Code),
            new("responsibleEmployee", "保管人", TableFieldKind.Text),
            new("status", "状态", TableFieldKind.Option),
            new("blocked", "已冻结", TableFieldKind.Boolean),
            new("notes", "备注", TableFieldKind.Text),
            new("createdAtUtc", "创建时间", TableFieldKind.DateTime)
        ]),
        new("files", "文件中心附件 (Files)", Permissions.BooksRead,
        [
            new("id", "附件ID", TableFieldKind.Integer),
            new("fileName", "文件名", TableFieldKind.Text),
            new("contentType", "MIME类型", TableFieldKind.Code),
            new("sizeBytes", "大小(字节)", TableFieldKind.Integer),
            new("sha256", "SHA-256", TableFieldKind.Code),
            new("entityType", "关联实体类型", TableFieldKind.Code),
            new("entityId", "关联实体ID", TableFieldKind.Integer),
            new("entityCode", "关联业务代码", TableFieldKind.Code),
            new("tags", "标签", TableFieldKind.Text),
            new("uploadedByUserId", "上传用户ID", TableFieldKind.Integer),
            new("uploadedAtUtc", "上传时间", TableFieldKind.DateTime)
        ])
    ];

    static readonly Dictionary<string, TableDatasetInfo> CatalogByName =
        Catalog.ToDictionary(d => d.Name, StringComparer.OrdinalIgnoreCase);

    /// Lists all dataset schemas exposed by the Unified Table Query Protocol.
    public IReadOnlyList<TableDatasetInfo> ListDatasets() => Catalog;

    /// Lists dataset schemas accessible for a specific user and book.
    public IReadOnlyList<TableDatasetInfo> ListDatasets(Caller caller)
    {
        EnsureBookExists(caller.BookId);
        return exec.Read(caller, Permissions.BooksRead, _ => Catalog);
    }

    /// Executes a Unified Table Query request against a live book dataset with RBAC enforcement.
    public TableQueryResult<Dictionary<string, object?>> Query(
        Caller caller,
        string dataset,
        TableQueryReq? req = null)
    {
        EnsureBookExists(caller.BookId);
        var normalized = NormalizeDatasetName(dataset);
        if (!CatalogByName.TryGetValue(normalized, out var info))
        {
            throw new NotFoundDomainException(
                $"未知数据集：{dataset}（可选：{string.Join(", ", Catalog.Select(c => c.Name))}）");
        }

        var (perm, canAr, canAp) = DatasetPermission(caller, info);
        var (rows, fast) = exec.Read(caller, perm, gl =>
        {
            var paged = PagedFast(gl, info.Name, req);
            return paged != null ? ((List<Dictionary<string, object?>>?)null, paged) : (LoadDatasetRows(caller, gl, info.Name, canAr, canAp), null);
        });
        return fast ?? TableQueryEngine.Execute(rows!, req);
    }

    /// 数据集查询的第一页不整表建行：没有搜索词、没有筛选、最多一个排序列（数据库能排的列）时，数据库按这一列排好直接取这一页的行
    /// （只对这一页的单据 / 分录建行），总数是表的行数。别的请求（搜索、筛选、多列排序、别的列）返回 null，走原来的整表筛选。
    /// 支持的数据集：documents（排序列 id / date / registerNo）、entries（no / date / docId / accountId / transactionNo / registerNo）。
    static TableQueryResult<Dictionary<string, object?>>? PagedFast(GlBook gl, string dataset, TableQueryReq? req)
    {
        if (dataset is not ("documents" or "entries")) return null;
        var q = req ?? new TableQueryReq();
        if (!string.IsNullOrWhiteSpace(q.Search)) return null;
        if (q.Filters != null && q.Filters.Any(f => f != null && !string.IsNullOrWhiteSpace(f.Field))) return null;
        var sorts = (q.Sorts ?? []).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Field)).ToList();
        if (sorts.Count > 1) return null;
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, TableQueryEngine.MinPageSize, TableQueryEngine.MaxPageSize);
        var skipL = (long)(page - 1) * pageSize;
        if (skipL > int.MaxValue / 2) return null;
        var skip = (int)skipL;
        var (field, desc) = sorts.Count == 0 ? (dataset == "documents" ? "pos" : "no", false) : (sorts[0].Field.Trim(), sorts[0].Desc);
        // 列名不分大小写（行是不分大小写的字典）
        string[] known = dataset == "documents" ? ["pos", "id", "date", "registerNo"] : ["no", "date", "docId", "accountId", "transactionNo", "registerNo"];
        var canon = known.FirstOrDefault(k => k.Equals(field, StringComparison.OrdinalIgnoreCase));
        if (canon == null) return null;
        List<Dictionary<string, object?>> items;
        int total;
        if (dataset == "documents")
        {
            var docs = gl.Docs.PageOf(canon, desc, skip, pageSize);
            if (docs == null) return null;
            var contacts = gl.M.Contacts.ByIds(docs.Select(d => (int)d.ContactId).Where(i => i != 0).Distinct().ToList()).ToDictionary(c => (int)c.Id);
            items = BuildDocumentRows(gl, docs, contacts);
            total = gl.Docs.Count;
        }
        else
        {
            var entries = gl.Entries.PageOf(canon, desc, skip, pageSize);
            if (entries == null) return null;
            var contacts = gl.M.Contacts.ByIds(entries.Select(e => (int)e.ContactId).Where(i => i != 0).Distinct().ToList()).ToDictionary(c => (int)c.Id);
            items = BuildEntryRows(gl, entries, contacts);
            total = gl.Entries.Count;
        }
        var totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)pageSize);
        return new TableQueryResult<Dictionary<string, object?>>(items, total, page, pageSize, totalPages);
    }

    void EnsureBookExists(int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException($"账套不存在：#{bookId}");
    }

    /// 数据集要的读权限；往来方和往来明细是“应收读或应付读”二选一，挑调用方有的那个，两个都没有时报原来的错。
    (string Perm, bool CanAr, bool CanAp) DatasetPermission(Caller caller, TableDatasetInfo info)
    {
        if (info.Name is "contacts" or "cv-entries")
        {
            access.RequireActiveUser(caller.UserId);
            var canAr = access.HasPermission(caller.UserId, caller.BookId, Permissions.ArRead);
            var canAp = access.HasPermission(caller.UserId, caller.BookId, Permissions.ApRead);
            if (!canAr && !canAp)
                throw new ForbiddenDomainException($"缺少所需权限：{Permissions.ArRead} 或 {Permissions.ApRead}", Permissions.ArRead);
            return (canAr ? Permissions.ArRead : Permissions.ApRead, canAr, canAp);
        }

        return (info.RequiredPermission, true, true);
    }

    List<Dictionary<string, object?>> LoadDatasetRows(
        Caller caller,
        GlBook gl,
        string dataset,
        bool canAr,
        bool canAp)
    {
        if (dataset == "fixed-assets")
        {
            return fixedAssets.ListAssets(caller)
                .Select(a => Row(
                    ("id", a.Id),
                    ("code", a.Code),
                    ("name", a.Name),
                    ("classCode", a.ClassCode),
                    ("subclassCode", a.SubclassCode),
                    ("locationCode", a.LocationCode),
                    ("serialNo", a.SerialNo),
                    ("responsibleEmployee", a.ResponsibleEmployee),
                    ("status", a.Status.ToString()),
                    ("blocked", a.Blocked),
                    ("notes", a.Notes),
                    ("createdAtUtc", a.CreatedAtUtc)))
                .ToList();
        }

        if (dataset == "files")
        {
            return files.ListByBook(caller)
                .Select(f => Row(
                    ("id", f.Id),
                    ("fileName", f.FileName),
                    ("contentType", f.ContentType),
                    ("sizeBytes", f.SizeBytes),
                    ("sha256", f.Sha256),
                    ("entityType", f.EntityType),
                    ("entityId", f.EntityId),
                    ("entityCode", f.EntityCode),
                    ("tags", string.Join(", ", f.Tags)),
                    ("uploadedByUserId", f.UploadedByUserId),
                    ("uploadedAtUtc", f.UploadedAtUtc)))
                .ToList();
        }

        {
            return dataset switch
            {
                "accounts" => BuildAccountRows(gl),
                "entries" => BuildEntryRows(gl),
                "documents" => BuildDocumentRows(gl),
                "contacts" => BuildContactRows(gl, canAr, canAp),
                "items" => BuildItemRows(gl),
                "taxes" => BuildTaxRows(gl),
                "fiscal-positions" => BuildFiscalPositionRows(gl),
                "vat-entries" => BuildVatEntryRows(gl),
                "wht-entries" => BuildWhtEntryRows(gl),
                "cv-entries" => BuildCvEntryRows(gl, canAr, canAp),
                "bank-accounts" => BuildBankAccountRows(gl),
                "bank-entries" => BuildBankEntryRows(gl),
                _ => throw new NotFoundDomainException($"未知数据集：{dataset}")
            };
        }
    }

    static List<Dictionary<string, object?>> BuildAccountRows(GlBook gl)
    {
        var (debitByAcc, creditByAcc) = gl.Entries.TurnoverByAccount(DateTime.MinValue, DateTime.MaxValue, true);

        return gl.M.Accounts.Select(a =>
        {
            var dr = debitByAcc.GetValueOrDefault(a.Id);
            var cr = creditByAcc.GetValueOrDefault(a.Id);
            return Row(
                ("id", a.Id),
                ("code", a.Code),
                ("name", a.Name),
                ("debit", dr),
                ("credit", cr),
                ("balance", dr - cr));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildEntryRows(GlBook gl, IEnumerable<GlEntry>? entries = null, IReadOnlyDictionary<int, Contact>? contacts = null)
    {
        var accById = IndexById(gl.M.Accounts, a => a.Id);
        var contactById = contacts ?? IndexById(gl.M.Contacts.ScanAll(), c => c.Id);

        // 整表扫描（剩余）：数据集查询先建全部行再筛选分页。
        return (entries ?? gl.Entries.ScanAll()).Select(e =>
        {
            accById.TryGetValue(e.AccountId, out var acc);
            contactById.TryGetValue(e.ContactId, out var contact);
            return Row(
                ("no", e.No),
                ("date", e.Date),
                ("docId", e.DocId),
                ("docNo", e.DocNo),
                ("accountId", e.AccountId),
                ("accountCode", acc?.Code ?? ""),
                ("accountName", acc?.Name ?? ""),
                ("debit", e.Debit),
                ("credit", e.Credit),
                ("net", e.Debit - e.Credit),
                ("contactId", e.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("memo", e.Memo),
                ("dept", e.Dept ?? ""),
                ("project", e.Project ?? ""),
                ("sourceCode", e.SourceCode),
                ("transactionNo", e.TransactionNo),
                ("registerNo", e.RegisterNo),
                ("reversed", e.Reversed),
                ("closing", e.Closing));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildDocumentRows(GlBook gl, IEnumerable<GlDoc>? docs = null, IReadOnlyDictionary<int, Contact>? contacts = null)
    {
        var contactById = contacts ?? IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;
        var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

        return (docs ?? gl.Docs.ScanAll()).Select(d =>
        {
            contactById.TryGetValue(d.ContactId, out var contact);
            var total = d.Kind == GlKind.Journal
                ? d.Lines.Sum(l => l.Debit)
                : d.Lines.Sum(l => l.NetAmount != 0m ? l.NetAmount : Money.Round(Math.Abs(l.Qty) * l.Price, decimals));

            return Row(
                ("id", d.Id),
                ("no", d.No),
                ("kind", d.Kind.ToString()),
                ("kindLabel", d.Kind.Text()),
                ("date", d.Date),
                ("dueDate", d.DueDate),
                ("contactId", d.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("extDocNo", d.ExtDocNo),
                ("currency", string.IsNullOrEmpty(d.Currency) ? lcy : d.Currency),
                ("rate", d.Rate),
                ("lineCount", d.Lines.Count),
                ("totalAmount", total),
                ("posted", d.Posted),
                ("correction", d.Correction),
                ("origin", d.Origin),
                ("dept", d.Dept ?? ""),
                ("project", d.Project ?? ""),
                ("registerNo", d.RegisterNo));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildContactRows(GlBook gl, bool canAr, bool canAp)
    {
        var fpById = IndexById(gl.M.FiscalPositions, fp => fp.Id);
        var lcy = gl.M.Company.Currency;

        return gl.M.Contacts.ScanAll()
            .Where(c => (canAr && c.IsCustomer) || (canAp && c.IsVendor) || (canAr && canAp))
            .Select(c =>
            {
                FiscalPosition? fp = c.FiscalPositionId is int fpId && fpById.TryGetValue(fpId, out var found) ? found : null;
                var role = (c.IsCustomer, c.IsVendor) switch
                {
                    (true, true) => "Both",
                    (true, false) => "Customer",
                    (false, true) => "Vendor",
                    _ => "Other"
                };

                return Row(
                    ("id", c.Id),
                    ("code", c.Code),
                    ("name", c.Name),
                    ("isCustomer", c.IsCustomer),
                    ("isVendor", c.IsVendor),
                    ("role", role),
                    ("vatRegNo", c.VatRegNo),
                    ("country", c.Country),
                    ("city", c.City),
                    ("currency", string.IsNullOrEmpty(c.Currency) ? lcy : c.Currency),
                    ("paymentTerms", c.PaymentTerms),
                    ("creditLimit", c.CreditLimit),
                    ("phone", c.Phone),
                    ("email", c.Email),
                    ("fiscalPosition", fp?.Code ?? ""));
            }).ToList();
    }

    static List<Dictionary<string, object?>> BuildItemRows(GlBook gl)
    {
        var values = gl.ItemValues();

        return gl.M.Items.ScanAll().Select(i => Row(
            ("id", i.Id),
            ("code", i.No),
            ("name", i.Name),
            ("type", i.Type.ToString()),
            ("unit", i.Unit),
            ("category", i.Category ?? ""),
            ("costing", i.Costing.ToString()),
            ("tracking", i.Tracking.ToString()),
            ("unitPrice", i.UnitPrice),
            ("standardCost", i.StandardCost),
            ("qtyOnHand", gl.ItemQty(i.Id)),
            ("inventoryValue", values.GetValueOrDefault(i.Id)),
            ("blocked", i.Blocked))).ToList();
    }

    static List<Dictionary<string, object?>> BuildTaxRows(GlBook gl) =>
        gl.M.Taxes.Select(t => Row(
            ("id", t.Id),
            ("code", t.Code),
            ("name", t.Name),
            ("category", t.Category.ToString()),
            ("scope", t.Scope.ToString()),
            ("amountType", t.AmountType.ToString()),
            ("rate", t.Rate),
            ("priceIncluded", t.PriceIncluded),
            ("compound", t.IncludeBaseAmount),
            ("trigger", t.Trigger.ToString()),
            ("returnForm", t.ReturnForm),
            ("sequence", t.Sequence),
            ("blocked", t.Blocked))).ToList();

    static List<Dictionary<string, object?>> BuildFiscalPositionRows(GlBook gl) =>
        gl.M.FiscalPositions.Select(fp => Row(
            ("id", fp.Id),
            ("code", fp.Code),
            ("name", fp.Name),
            ("description", fp.Description),
            ("ruleCount", fp.TaxMaps.Count))).ToList();

    static List<Dictionary<string, object?>> BuildVatEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var taxById = IndexById(gl.M.Taxes, t => t.Id);

        return gl.VatEntries.ScanAll().Select(v =>
        {
            contactById.TryGetValue(v.ContactId, out var contact);
            taxById.TryGetValue(v.TaxId, out var tax);
            return Row(
                ("no", v.No),
                ("postingDate", v.PostingDate),
                ("vatDate", v.VatDate),
                ("docNo", v.DocNo),
                ("docType", v.DocType),
                ("type", v.Type.ToString()),
                ("taxId", v.TaxId),
                ("taxCode", gl.TaxCodeOf(v)),
                ("taxName", tax?.Name ?? v.TaxName),
                ("base", v.Base),
                ("amount", v.Amount),
                ("nonDeductible", v.NonDeductible),
                ("contactId", v.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("vatRegNo", v.VatRegNo),
                ("tags", string.Join(", ", v.Tags)),
                ("unrealized", v.IsUnrealized),
                ("closed", v.Closed),
                ("reversed", v.Reversed));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildWhtEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);

        return gl.WhtEntries.ScanAll().Select(w =>
        {
            contactById.TryGetValue(w.ContactId, out var contact);
            return Row(
                ("no", w.No),
                ("date", w.Date),
                ("docNo", w.DocNo),
                ("invoiceNo", w.InvoiceNo),
                ("type", w.Type.ToString()),
                ("contactId", w.ContactId),
                ("contactName", contact?.Name ?? ""),
                ("vatRegNo", w.VatRegNo),
                ("taxCode", gl.TaxCodeOf(w)),
                ("returnForm", w.ReturnForm),
                ("revenueType", w.RevenueType),
                ("base", w.Base),
                ("percent", w.Percent),
                ("amount", w.Amount),
                ("certificateNo", w.CertificateNo));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildCvEntryRows(GlBook gl, bool canAr, bool canAp)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;

        return gl.CvEntries.ScanAll()
            .Where(e => (canAr && e.Side == CvSide.Customer) || (canAp && e.Side == CvSide.Vendor))
            .Select(e =>
            {
                contactById.TryGetValue(e.ContactId, out var contact);
                return Row(
                    ("no", e.No),
                    ("side", e.Side.ToString()),
                    ("contactId", e.ContactId),
                    ("contactCode", contact?.Code ?? ""),
                    ("contactName", contact?.Name ?? ""),
                    ("date", e.Date),
                    ("dueDate", e.DueDate),
                    ("docType", e.DocType.ToString()),
                    ("docNo", e.DocNo),
                    ("extDocNo", e.ExtDocNo),
                    ("description", e.Description),
                    ("currency", string.IsNullOrEmpty(e.Currency) ? lcy : e.Currency),
                    ("amount", e.Amount),
                    ("amountLcy", e.AmountLcy),
                    ("remaining", e.Remaining),
                    ("remainingLcy", e.RemainingLcy),
                    ("open", e.Open),
                    ("reversed", e.Reversed));
            }).ToList();
    }

    static List<Dictionary<string, object?>> BuildBankAccountRows(GlBook gl)
    {
        var accById = IndexById(gl.M.Accounts, a => a.Id);
        var lcy = gl.M.Company.Currency;
        var balByBank = new Dictionary<int, (decimal Amt, decimal Lcy)>();

        foreach (var e in gl.BankEntries.ScanAll())
        {
            var cur = balByBank.GetValueOrDefault(e.BankAccountId);
            balByBank[e.BankAccountId] = (cur.Amt + e.Amount, cur.Lcy + e.AmountLcy);
        }

        return gl.M.BankAccounts.Select(b =>
        {
            accById.TryGetValue(b.AccountId, out var acc);
            var bal = balByBank.GetValueOrDefault(b.Id);
            return Row(
                ("id", b.Id),
                ("code", b.Code),
                ("name", b.Name),
                ("bankAccountNo", b.BankAccountNo),
                ("currency", string.IsNullOrEmpty(b.Currency) ? lcy : b.Currency),
                ("postingGroup", b.PostingGroup),
                ("glAccountCode", acc?.Code ?? ""),
                ("balance", bal.Amt),
                ("balanceLcy", bal.Lcy),
                ("lastStatementNo", b.LastStatementNo),
                ("balanceLastStatement", b.BalanceLastStatement));
        }).ToList();
    }

    static List<Dictionary<string, object?>> BuildBankEntryRows(GlBook gl)
    {
        var contactById = IndexById(gl.M.Contacts.ScanAll(), c => c.Id);
        var lcy = gl.M.Company.Currency;

        return gl.BankEntries.ScanAll().Select(e =>
        {
            contactById.TryGetValue(e.ContactId, out var contact);
            return Row(
                ("no", e.No),
                ("bankAccountId", e.BankAccountId),
                ("bankCode", gl.BankCodeOf(e)),
                ("date", e.Date),
                ("docType", e.DocType),
                ("docNo", e.DocNo),
                ("description", e.Description),
                ("currency", string.IsNullOrEmpty(e.Currency) ? lcy : e.Currency),
                ("amount", e.Amount),
                ("amountLcy", e.AmountLcy),
                ("open", e.Open),
                ("statementStatus", e.StatementStatus.ToString()),
                ("statementNo", e.StatementNo),
                ("contactName", contact?.Name ?? ""),
                ("reversed", e.Reversed));
        }).ToList();
    }

    static string NormalizeDatasetName(string raw) =>
        (raw ?? "").Trim().ToLowerInvariant().Replace('_', '-');

    static Dictionary<int, T> IndexById<T>(IEnumerable<T> items, Func<T, int> keySelector)
    {
        var map = new Dictionary<int, T>();
        foreach (var item in items)
            map[keySelector(item)] = item;
        return map;
    }

    static Dictionary<string, object?> Row(params (string Key, object? Value)[] fields)
    {
        var dict = new Dictionary<string, object?>(fields.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in fields)
            dict[key] = value;
        return dict;
    }
}

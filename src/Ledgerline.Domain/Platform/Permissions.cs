namespace Ledgerline.Domain.Platform;

public sealed record PermissionDef(
    string Code,
    string Module,
    string Action,
    string Label,
    string Description);

/// Canonical Module × Action RBAC permission catalog and built-in role presets.
public static class Permissions
{
    // General Ledger
    public const string GlRead = "gl:read";
    public const string GlPost = "gl:post";
    public const string GlReverse = "gl:reverse";
    public const string GlClose = "gl:close";
    public const string GlCoaManage = "gl:coa_manage";

    // Tax
    public const string TaxRead = "tax:read";
    public const string TaxManage = "tax:manage";
    public const string TaxReturn = "tax:return";

    // AR / AP
    public const string ArRead = "ar:read";
    public const string ArWrite = "ar:write";
    public const string ArApply = "ar:apply";
    public const string ApRead = "ap:read";
    public const string ApWrite = "ap:write";
    public const string ApApply = "ap:apply";

    // Banking
    public const string BankRead = "bank:read";
    public const string BankWrite = "bank:write";
    public const string BankReconcile = "bank:reconcile";

    // Inventory & Trade
    public const string InventoryRead = "inventory:read";
    public const string InventoryWrite = "inventory:write";
    public const string InventoryCost = "inventory:cost";
    public const string TradeRead = "trade:read";
    public const string TradeWrite = "trade:write";

    // Reports & Settings
    public const string ReportsRead = "reports:read";
    public const string ReportsExport = "reports:export";
    public const string SettingsRead = "settings:read";
    public const string SettingsManage = "settings:manage";

    // Platform Governance
    public const string BooksRead = "books:read";
    public const string BooksManage = "books:manage";
    public const string UsersRead = "users:read";
    public const string UsersManage = "users:manage";
    public const string RolesManage = "roles:manage";
    public const string AuditRead = "audit:read";

    public static readonly IReadOnlyList<PermissionDef> Catalog =
    [
        new(GlRead, "总账", "read", "查看总账", "查看科目表、总账分录、已过账单据与过账批次"),
        new(GlPost, "总账", "post", "过账凭证", "直接过账普通凭证与业务单据"),
        new(GlReverse, "总账", "reverse", "冲销交易", "冲销已过账凭证交易"),
        new(GlClose, "总账", "close", "期末结账", "执行年结损益结转与调整允许过账期间"),
        new(GlCoaManage, "总账", "coa_manage", "管理科目表", "新增、修改科目与安全修改科目代码"),

        new(TaxRead, "税务", "read", "查看税务", "查看税种、映射规则、VAT/WHT 分录与申报表"),
        new(TaxManage, "税务", "manage", "配置税种", "新增/修改纯配置化税种、分配行与税务映射规则"),
        new(TaxReturn, "税务", "return", "税务申报", "建议、发布、提交与结算增值税申报表"),

        new(ArRead, "应收", "read", "查看应收", "查看客户档案、应收分类账与账龄"),
        new(ArWrite, "应收", "write", "录单收款", "新增客户、开具销售发票与直接收款单"),
        new(ArApply, "应收", "apply", "应收核销", "核销/冲销核销客户往来分录、发出催款单"),

        new(ApRead, "应付", "read", "查看应付", "查看供应商档案、应付分类账与账龄"),
        new(ApWrite, "应付", "write", "录单付款", "新增供应商、录入采购发票/费用账单与直接付款单"),
        new(ApApply, "应付", "apply", "应付核销", "核销/冲销核销供应商往来分录"),

        new(BankRead, "银行", "read", "查看银行", "查看银行账户、银行流水与余额"),
        new(BankWrite, "银行", "write", "管理银行账户", "新增银行账户、修改账户代码与外币设置"),
        new(BankReconcile, "银行", "reconcile", "银行对账", "导入对账单、自动匹配与过账银行余额调节表"),

        new(InventoryRead, "存货", "read", "查看存货", "查看商品主数据、库存分类账与存货估值"),
        new(InventoryWrite, "存货", "write", "管理存货", "维护商品档案、库存调整、调拨与盘点"),
        new(InventoryCost, "存货", "cost", "成本核算", "运行调整成本（Adjust Cost）与分摊采购费用"),

        new(TradeRead, "进销存", "read", "查看订单", "查看采购订单、销售订单与价格表"),
        new(TradeWrite, "进销存", "write", "管理订单", "创建、收货、发货与开票订单"),

        new(ReportsRead, "报表", "read", "查看报表", "查看试算平衡、利润表、资产负债表与财务报表定义"),
        new(ReportsExport, "报表", "export", "导出报表", "导出财务报表与分类账明细"),

        new(SettingsRead, "设置", "read", "查看设置", "查看币种汇率、仓库、维度与变更日志"),
        new(SettingsManage, "设置", "manage", "修改设置", "维护币种汇率、汇兑调整、付款条件与基础主数据"),

        new(BooksRead, "多账套", "read", "查看账套", "查看当前用户有权访问的账套列表与摘要"),
        new(BooksManage, "多账套", "manage", "管理账套", "新建、复制、改码、归档与重置账套"),

        new(UsersRead, "权限管理", "read", "查看用户与成员", "查看用户列表与账套成员分配"),
        new(UsersManage, "权限管理", "manage", "管理用户与成员", "新增/停用用户、重置密码与分配账套角色"),
        new(RolesManage, "权限管理", "roles", "管理角色权限", "创建自定义角色并配置模块×动作权限矩阵"),
        new(AuditRead, "安全审计", "read", "查看安全日志", "查看登录、鉴权、账套与权限变更审计记录")
    ];

    public static readonly HashSet<string> AllCodes =
        Catalog.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsValid(string code) => AllCodes.Contains(code);

    public static IReadOnlyList<RoleDefinition> CreateBuiltInRoles() =>
    [
        new RoleDefinition
        {
            Id = 1,
            Code = "owner",
            Name = "账套所有者",
            Description = "拥有账套全部业务、账套治理、成员与角色权限",
            IsSystem = true,
            Permissions = new HashSet<string>(AllCodes, StringComparer.OrdinalIgnoreCase)
        },
        new RoleDefinition
        {
            Id = 2,
            Code = "admin",
            Name = "系统管理员",
            Description = "管理日常业务设置、用户成员与安全审计，可管理账套配置",
            IsSystem = true,
            Permissions = new HashSet<string>(AllCodes.Where(c => c != RolesManage), StringComparer.OrdinalIgnoreCase)
        },
        new RoleDefinition
        {
            Id = 3,
            Code = "accountant",
            Name = "会计主管",
            Description = "总账过账与结账、税务配置与申报、应收应付核销、银行对账、存货成本核算与报表",
            IsSystem = true,
            Permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                GlRead, GlPost, GlReverse, GlClose, GlCoaManage,
                TaxRead, TaxManage, TaxReturn,
                ArRead, ArWrite, ArApply,
                ApRead, ApWrite, ApApply,
                BankRead, BankWrite, BankReconcile,
                InventoryRead, InventoryWrite, InventoryCost,
                TradeRead,
                ReportsRead, ReportsExport,
                SettingsRead, SettingsManage,
                BooksRead
            }
        },
        new RoleDefinition
        {
            Id = 4,
            Code = "sales",
            Name = "销售与应收专员",
            Description = "维护客户、销售订单、销售开票与应收收款查看",
            IsSystem = true,
            Permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ArRead, ArWrite, TradeRead, TradeWrite, InventoryRead, TaxRead, ReportsRead, BooksRead
            }
        },
        new RoleDefinition
        {
            Id = 5,
            Code = "purchase",
            Name = "采购与应付专员",
            Description = "维护供应商、采购订单、收货入库与应付账单录入",
            IsSystem = true,
            Permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ApRead, ApWrite, TradeRead, TradeWrite, InventoryRead, InventoryWrite, TaxRead, ReportsRead, BooksRead
            }
        },
        new RoleDefinition
        {
            Id = 6,
            Code = "viewer",
            Name = "只读审计员",
            Description = "只读查看所有财务账簿、税务分录、分类账与报表，不可修改或过账",
            IsSystem = true,
            Permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                GlRead, TaxRead, ArRead, ApRead, BankRead, InventoryRead, TradeRead,
                ReportsRead, SettingsRead, BooksRead, AuditRead
            }
        }
    ];
}

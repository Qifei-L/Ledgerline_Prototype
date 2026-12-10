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

    public static IReadOnlyList<PermissionDef> Catalog => L.Cached<IReadOnlyList<PermissionDef>>(() => [
        new(GlRead, L.T("General ledger"), "read", L.T("View general ledger"), L.T("View the chart of accounts, G/L entries, posted documents and posting batches")),
        new(GlPost, L.T("General ledger"), "post", L.T("Post vouchers"), L.T("Post ordinary vouchers and business documents directly")),
        new(GlReverse, L.T("General ledger"), "reverse", L.T("Reverse transactions"), L.T("Reverse posted voucher transactions")),
        new(GlClose, L.T("General ledger"), "close", L.T("Period close"), L.T("Run the year-end profit and loss close and adjust the allowed posting period")),
        new(GlCoaManage, L.T("General ledger"), "coa_manage", L.T("Manage chart of accounts"), L.T("Add and change accounts and change account codes safely")),

        new(TaxRead, L.T("Tax"), "read", L.T("View tax"), L.T("View tax types, mapping rules, VAT/WHT entries and returns")),
        new(TaxManage, L.T("Tax"), "manage", L.T("Configure tax types"), L.T("Add/change configuration-only tax types, allocation lines and tax mapping rules")),
        new(TaxReturn, L.T("Tax"), "return", L.T("Tax returns"), L.T("Suggest, release, submit and settle VAT returns")),

        new(ArRead, L.T("Receivable"), "read", L.T("View receivables"), L.T("View customer records, the receivables ledger and aging")),
        new(ArWrite, L.T("Receivable"), "write", L.T("Enter and receive"), L.T("Add customers, issue sales invoices and direct receipt vouchers")),
        new(ArApply, L.T("Receivable"), "apply", L.T("Receivables application"), L.T("Apply/unapply customer ledger entries and issue reminders")),

        new(ApRead, L.T("Payable"), "read", L.T("View payables"), L.T("View vendor records, the payables ledger and aging")),
        new(ApWrite, L.T("Payable"), "write", L.T("Enter and pay"), L.T("Add vendors, enter purchase invoices/expense bills and direct payment vouchers")),
        new(ApApply, L.T("Payable"), "apply", L.T("Payables application"), L.T("Apply/unapply vendor ledger entries")),

        new(BankRead, L.T("Bank"), "read", L.T("View bank"), L.T("View bank accounts, bank transactions and balances")),
        new(BankWrite, L.T("Bank"), "write", L.T("Manage bank accounts"), L.T("Add bank accounts and change account codes and foreign currency settings")),
        new(BankReconcile, L.T("Bank"), "reconcile", L.T("Bank reconciliation"), L.T("Import statements, match automatically and post bank reconciliation adjustments")),

        new(InventoryRead, L.T("Inventory"), "read", L.T("View inventory"), L.T("View item master data, the item ledger and inventory valuation")),
        new(InventoryWrite, L.T("Inventory"), "write", L.T("Manage inventory"), L.T("Maintain item records, inventory adjustments, transfers and counts")),
        new(InventoryCost, L.T("Inventory"), "cost", L.T("Costing"), L.T("Run Adjust Cost and allocate purchase charges")),

        new(TradeRead, L.T("Purchasing and sales"), "read", L.T("View orders"), L.T("View purchase orders, sales orders and price lists")),
        new(TradeWrite, L.T("Purchasing and sales"), "write", L.T("Manage orders"), L.T("Create, receive, ship and invoice orders")),

        new(ReportsRead, L.T("Reports"), "read", L.T("View reports"), L.T("View the trial balance, income statement, balance sheet and financial report definitions")),
        new(ReportsExport, L.T("Reports"), "export", L.T("Export reports"), L.T("Export financial reports and ledger details")),

        new(SettingsRead, L.T("Settings"), "read", L.T("View settings"), L.T("View currency exchange rates, warehouses, dimensions and the change log")),
        new(SettingsManage, L.T("Settings"), "manage", L.T("Change settings"), L.T("Maintain currency exchange rates, exchange adjustments, payment terms and basic master data")),

        new(BooksRead, L.T("Multiple books"), "read", L.T("View books"), L.T("View the list and summary of books the current user can access")),
        new(BooksManage, L.T("Multiple books"), "manage", L.T("Manage books"), L.T("Create, copy, recode, archive and reset books")),

        new(UsersRead, L.T("Permission management"), "read", L.T("View users and members"), L.T("View the user list and book member assignments")),
        new(UsersManage, L.T("Permission management"), "manage", L.T("Manage users and members"), L.T("Add/disable users, reset passwords and assign book roles")),
        new(RolesManage, L.T("Permission management"), "roles", L.T("Manage role permissions"), L.T("Create custom roles and configure the module × action permission matrix")),
        new(AuditRead, L.T("Security audit"), "read", L.T("View security log"), L.T("View audit records of sign-ins, authentication, books and permission changes"))
    ]);

    public static readonly HashSet<string> AllCodes =
        Catalog.Select(p => p.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsValid(string code) => AllCodes.Contains(code);

    public static IReadOnlyList<RoleDefinition> CreateBuiltInRoles() =>
    [
        new RoleDefinition
        {
            Id = 1,
            Code = "owner",
            Name = L.T("Book owner"),
            Description = L.T("Has all business, book governance, member and role permissions of the book"),
            IsSystem = true,
            Permissions = new HashSet<string>(AllCodes, StringComparer.OrdinalIgnoreCase)
        },
        new RoleDefinition
        {
            Id = 2,
            Code = "admin",
            Name = L.T("System administrator"),
            Description = L.T("Manages daily business settings, users, members and security audit; can manage book configuration"),
            IsSystem = true,
            Permissions = new HashSet<string>(AllCodes.Where(c => c != RolesManage), StringComparer.OrdinalIgnoreCase)
        },
        new RoleDefinition
        {
            Id = 3,
            Code = "accountant",
            Name = L.T("Accounting manager"),
            Description = L.T("General ledger posting and close, tax setup and returns, receivables/payables application, bank reconciliation, inventory costing and reports"),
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
            Name = L.T("Sales and receivables clerk"),
            Description = L.T("Maintains customers, sales orders and sales invoices and views receipts"),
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
            Name = L.T("Purchasing and payables clerk"),
            Description = L.T("Maintains vendors, purchase orders, receipts and payable bill entry"),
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
            Name = L.T("Read-only auditor"),
            Description = L.T("Views all financial books, tax entries, ledgers and reports read-only; cannot change or post"),
            IsSystem = true,
            Permissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                GlRead, TaxRead, ArRead, ApRead, BankRead, InventoryRead, TradeRead,
                ReportsRead, SettingsRead, BooksRead, AuditRead
            }
        }
    ];
}

using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Trade;

public sealed class TradeNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules =>
    [
        new("Sales", "Sales", "/sales/invoices", Order: 20),
        new("Purchases", "Purchases", "/purchases/bills", Order: 30),
    ];

    public IEnumerable<NavPageItem> Pages =>
    [
        // ── SALES MODULE ──
        new("sales.orders", "Sales", "Documents", "Sales Orders", "/sales/orders", Icons.Material.Outlined.Description, "sales order so 销售订单 订单"),
        new("sales.invoices", "Sales", "Documents", "Sales Invoices", "/sales/invoices", Icons.Material.Outlined.Receipt, "sales invoice si ar 销售发票 发票 应收"),
        new("sales.creditmemos", "Sales", "Documents", "Sales Credit Memos", "/sales/credit-memos", Icons.Material.Outlined.AssignmentReturn, "sales credit memo return 销售贷项通知单 红字发票"),
        new("sales.blankets", "Sales", "Documents", "Blanket Orders", "/trade/sales/blankets", Icons.Material.Outlined.Inventory, "sales blanket order 框架订单"),
        new("sales.adv", "Sales", "Documents", "Returns & Prepayments", "/trade/sales-advanced", Icons.Material.Outlined.Replay, "sales return debit note prepayment reminder 退货 预收 催款"),

        new("sales.customers", "Sales", "Ledgers & Master", "Customers", "/trade/sales/customers", Icons.Material.Outlined.PeopleOutline, "customers ar 客户 客户档案"),
        new("sales.ledger", "Sales", "Ledgers & Master", "Customer Ledger", "/trade/sales/ledger", Icons.Material.Outlined.ListAlt, "customer ledger ar entries 客户往来账 应收明细"),

        new("sales.pg", "Sales", "Setup & Tools", "Customer Posting Groups", "/trade/sales/posting-groups", Icons.Material.Outlined.Tune, "customer posting group 客户过账组"),
        new("sales.shipto", "Sales", "Setup & Tools", "Ship-To Addresses", "/trade/sales/ship-to", Icons.Material.Outlined.LocalShipping, "ship to address 收货地址"),
        new("sales.pricing", "Sales", "Setup & Tools", "Price Lists & Discounts", "/trade/pricing", Icons.Material.Outlined.Sell, "pricing price list discount 价格表 折扣"),
        new("sales.pricegroups", "Sales", "Setup & Tools", "Price & Disc. Groups", "/trade/sales/price-groups", Icons.Material.Outlined.Discount, "price discount group 价格组 折扣组"),
        new("sales.invdisc", "Sales", "Setup & Tools", "Invoice Discounts", "/trade/sales/inv-discounts", Icons.Material.Outlined.Percent, "invoice discount 发票折扣"),
        new("sales.recurring", "Sales", "Setup & Tools", "Recurring Lines", "/trade/sales/recurring", Icons.Material.Outlined.Repeat, "recurring sales lines 循环行"),
        new("sales.fincharges", "Sales", "Setup & Tools", "Finance Charges", "/trade/sales/fin-charges", Icons.Material.Outlined.RequestQuote, "finance charges interest 滞纳金 财务费用"),

        // ── PURCHASES MODULE ──
        new("purch.orders", "Purchases", "Documents", "Purchase Orders", "/purchases/orders", Icons.Material.Outlined.ShoppingCart, "purchase order po 采购订单 订单"),
        new("purch.bills", "Purchases", "Documents", "Purchase Bills", "/purchases/bills", Icons.Material.Outlined.ReceiptLong, "purchase bill invoice ap 采购账单 采购发票 应付"),
        new("purch.creditmemos", "Purchases", "Documents", "Purchase Credit Memos", "/purchases/credit-memos", Icons.Material.Outlined.AssignmentReturn, "purchase credit memo return 采购贷项通知单"),
        new("purch.blankets", "Purchases", "Documents", "Blanket Orders", "/trade/purchases/blankets", Icons.Material.Outlined.Inventory, "purchase blanket order 采购框架订单"),
        new("purch.reqs", "Purchases", "Documents", "Requisitions", "/trade/purchases/requisitions", Icons.Material.Outlined.FactCheck, "purchase requisition 请购单"),
        new("purch.adv", "Purchases", "Documents", "Returns & Prepayments", "/trade/purchases-advanced", Icons.Material.Outlined.Replay, "purchase return debit note prepayment 采购退货 预付"),

        new("purch.vendors", "Purchases", "Ledgers & Master", "Vendors", "/trade/purchases/vendors", Icons.Material.Outlined.Storefront, "vendors ap 供应商 供应商档案"),
        new("purch.ledger", "Purchases", "Ledgers & Master", "Vendor Ledger", "/trade/purchases/ledger", Icons.Material.Outlined.ListAlt, "vendor ledger ap entries 供应商往来账 应付明细"),

        new("purch.pg", "Purchases", "Setup & Tools", "Vendor Posting Groups", "/trade/purchases/posting-groups", Icons.Material.Outlined.Tune, "vendor posting group 供应商过账组"),
        new("purch.banks", "Purchases", "Setup & Tools", "Vendor Bank Accounts", "/trade/purchases/bank-accounts", Icons.Material.Outlined.AccountBalance, "vendor bank account 供应商银行账户"),
        new("purch.invdisc", "Purchases", "Setup & Tools", "Invoice Discounts", "/trade/purchases/inv-discounts", Icons.Material.Outlined.Percent, "purchase invoice discount 采购发票折扣"),
        new("purch.recurring", "Purchases", "Setup & Tools", "Recurring Lines", "/trade/purchases/recurring", Icons.Material.Outlined.Repeat, "recurring purchase lines 循环采购行"),
        new("purch.suggest", "Purchases", "Setup & Tools", "Suggest Payments", "/trade/purchases/suggest-pay", Icons.Material.Outlined.Payments, "suggest vendor payments 建议付款"),
    ];
}

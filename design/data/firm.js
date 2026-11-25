// 样张数据：金边明达会计师事务所（后端演示账套 demo/accounting-firm-2026-11.json，2026 年 11 月，本币 USD，增值税 10 %，泰铢客户）。
// 11 月的单据、分录、金额照演示账套；12 月的几张（PI-0008…、RC-0008…、对账单 2）是设计样张，接着演示账套往下走。
// 编号按设计的规则：未过账 SI- / PI-，已过账 PSI- / PPI-（演示账套里已过账的 SI-001 = 这里的 PSI-0001，PI-001 = PPI-0001），收款 RC-，付款 PY-。
// 工作日期 2026-12-08：11 月在结账，12 月的银行流水已经进来。
const FIRM = { name: "金边明达会计师事务所有限公司", short: "明达会计师事务所", ini: "MD", book: "2026 账簿", lcy: "USD", workDate: "2026-12-08", user: "Sokha Chan" };

// 科目（KH 起始账套 + 专业服务业行业包）
const GL = {
  "1002": "银行存款（ABA Bank）", "1122": "应收账款", "1123": "预付账款", "1126": "预缴利润税", "2202": "应付账款", "220202": "应付账款—暂估", "2203": "预收账款",
  "222101": "销项税（Output VAT）", "222102": "进项税（Input VAT）", "222103": "应交增值税（结算）", "222104": "反向征收增值税（境外服务）", "222106": "应交预缴利润税",
  "222107": "应交工资薪金税（ToS）", "222121": "应交预扣税—居民", "222122": "应交预扣税—非居民", "224102": "其他应付款—代收代缴", "224103": "其他应付款—社保（NSSF）",
  "4001": "实收资本", "4104": "未分配利润", "600111": "记账服务收入", "600112": "报税服务收入", "600113": "审计支持收入",
  "660201": "管理费用—招待费", "660202": "管理费用—租金", "660203": "管理费用—专业服务费", "660204": "管理费用—境外 IT 服务", "660205": "管理费用—工资薪金",
  "660206": "管理费用—社保（NSSF 雇主缴费）", "660207": "管理费用—水电费", "660208": "管理费用—办公用品", "660209": "管理费用—网络与保洁",
  "660302": "财务费用—汇兑损益（已实现）", "660303": "财务费用—汇兑损益（未实现）", "660304": "财务费用—现金折扣", "660305": "财务费用—银行手续费", "660306": "财务费用—付款容差",
};
const glName = no => `${no} ${GL[no] || ""}`;

// 客户、供应商（演示账套 create_master）
const CUSTS = {
  C00110: { name: "Mekong Agro Trading Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
  C00120: { name: "Sovann Construction Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
  C00130: { name: "Lotus Garment Supplies Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
  C00140: { name: "Angkor Digital Solutions Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
  C00150: { name: "Riverside Boutique Hotel Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
  C00160: { name: "Siam Retail Holdings Public Co., Ltd.", terms: "60天", cur: "THB", vatBus: "出口" },
  C00170: { name: "Golden Rice Export Co., Ltd.", terms: "30天", cur: "USD", vatBus: "国内" },
};
const VENDS = {
  V00110: { name: "Lucky Office Supply & Stationery", terms: "30天", vatBus: "国内", whtBus: "" },
  V00120: { name: "Electricité du Cambodge (EDC)", terms: "立即付款", vatBus: "国内", whtBus: "" },
  V00130: { name: "Malis Restaurant", terms: "立即付款", vatBus: "国内", whtBus: "" },
  V00140: { name: "Sok Dara（办公室业主，BKK1）", terms: "立即付款", vatBus: "个人", whtBus: "居民个人" },
  V00150: { name: "Sophea Lim（外聘审计助理）", terms: "30天", vatBus: "个人", whtBus: "居民个人" },
  V00160: { name: "Bangkok Cloud IT Services Co., Ltd.", terms: "30天", vatBus: "境外", whtBus: "非居民" },
};
// 预扣税过账设置（KH 起始账套）：业务组 × 产品组 → %
const WHT_PCT = { "居民个人|租金": 10, "居民个人|服务": 15, "非居民|服务": 14, "非居民|租金": 14, "居民企业|服务": 0, "居民企业|租金": 10 };

// 客户分类账分录（截至 12-08，12 月还没过账）。amt / rem 是原币，lcy 是本币（USD）
// 剩余金额 rem ≠ 0 = 未结。到期日 = 单据日期 + 付款条件
const CLE = [
  { e: 1, date: "2026-11-05", type: "发票", no: "PSI-0001", cust: "C00110", desc: "2026 年 11 月记账服务", cur: "USD", amt: 880, rem: 0, due: "2026-12-05" },
  { e: 2, date: "2026-11-05", type: "发票", no: "PSI-0002", cust: "C00120", desc: "2026 年 11 月记账服务", cur: "USD", amt: 880, rem: 480, due: "2026-12-05" },
  { e: 3, date: "2026-11-05", type: "发票", no: "PSI-0003", cust: "C00130", desc: "2026 年 11 月记账服务", cur: "USD", amt: 880, rem: 880, due: "2026-12-05" },
  { e: 4, date: "2026-11-05", type: "发票", no: "PSI-0004", cust: "C00140", desc: "2026 年 11 月记账服务", cur: "USD", amt: 880, rem: 880, due: "2026-12-05", maxTol: 1 },
  { e: 5, date: "2026-11-05", type: "发票", no: "PSI-0005", cust: "C00150", desc: "2026 年 11 月记账服务、年审支持", cur: "USD", amt: 3630, rem: 0, due: "2026-12-05" },
  { e: 6, date: "2026-11-05", type: "发票", no: "PSI-0006", cust: "C00160", desc: "2026 年 10 月集团报表包", cur: "THB", amt: 120000, rem: 0, due: "2027-01-04", lcy: 3396 },
  { e: 7, date: "2026-11-05", type: "发票", no: "PSI-0007", cust: "C00170", desc: "常年顾问：2026 年 11 月", cur: "USD", amt: 1320, rem: 1320, due: "2026-12-05", maxTol: 1 },
  { e: 8, date: "2026-11-24", type: "发票", no: "PSI-0008", cust: "C00140", desc: "税务登记信息变更", cur: "USD", amt: 385, rem: 385, due: "2026-12-24", maxTol: 1 },
  { e: 9, date: "2026-11-27", type: "发票", no: "PSI-0009", cust: "C00160", desc: "2026 年 11 月集团报表包", cur: "THB", amt: 120000, rem: 120000, due: "2027-01-26", lcy: 3540 },
  { e: 10, date: "2026-11-20", type: "发票", no: "DN-0001", cust: "C00130", desc: "代缴 2026 年 10 月增值税（借项通知单）", cur: "USD", amt: 860, rem: 0, due: "2026-12-20", pg: "代收代缴" },
];
// 供应商分类账分录：11 月的都付清了；PPI-0007 是 12-02 过账的文具发票（单据上的付款条件改成 1M(8D)：8 天内付款折扣 2 %）
const VLE = [
  { e: 7, date: "2026-12-02", type: "发票", no: "PPI-0007", ext: "LOS-56120", vend: "V00110", desc: "文具、打印纸、档案柜", cur: "USD", amt: -495, rem: -495, due: "2027-01-02", discDate: "2026-12-10", disc: -9.9, maxTol: 1 },
];

// 银行账户分类账分录：ABA Bank（USD），11 月（演示账套的收付款）
const BLE = [
  { e: 1, date: "2026-11-02", no: "GJ-0001", desc: "股东实缴资本", amt: 40000 },
  { e: 2, date: "2026-11-03", no: "PY-0001", desc: "11 月租金（扣预扣税 10%）· Sok Dara", amt: -1800 },
  { e: 3, date: "2026-11-10", no: "RC-0001", desc: "收到客户代缴款：2026 年 10 月增值税 · Sovann", amt: 1250 },
  { e: 4, date: "2026-11-12", no: "GJ-0002", desc: "代客户向税务总局缴纳 10 月增值税 · Sovann", amt: -1250 },
  { e: 5, date: "2026-11-14", no: "RC-0002", desc: "收款 PSI-0005 · Riverside Boutique Hotel", amt: 3630 },
  { e: 6, date: "2026-11-14", no: "RC-0002", desc: "收款 PSI-0005 银行手续费", amt: -3 },
  { e: 7, date: "2026-11-18", no: "RC-0003", desc: "收款 PSI-0001 · Mekong Agro", amt: 880 },
  { e: 8, date: "2026-11-18", no: "RC-0004", desc: "部分收款 PSI-0002 · Sovann", amt: 400 },
  { e: 9, date: "2026-11-20", no: "PY-0002", desc: "EDC 电费水费", amt: -374 },
  { e: 10, date: "2026-11-20", no: "PY-0003", desc: "文具 · Lucky Office Supply", amt: -203.5 },
  { e: 11, date: "2026-11-20", no: "DN-0001", desc: "代缴 10 月增值税 · Lotus Garment", amt: -860 },
  { e: 12, date: "2026-11-21", no: "PY-0004", desc: "客户午餐招待 · Malis Restaurant", amt: -132 },
  { e: 13, date: "2026-11-25", no: "RC-0005", desc: "收款 PSI-0006（泰铢 120,000.00）· Siam Retail", amt: 3480 },
  { e: 14, date: "2026-11-25", no: "PY-0005", desc: "11 月 IT 服务（扣预扣税 14%）· Bangkok Cloud", amt: -516 },
  { e: 15, date: "2026-11-25", no: "PY-0005", desc: "酒店年审外勤（扣预扣税 15%）· Sophea Lim", amt: -765 },
  { e: 16, date: "2026-11-27", no: "RC-0006", desc: "预收 12 月记账服务费 · Riverside Boutique Hotel", amt: 1650 },
  { e: 17, date: "2026-11-27", no: "RC-0007", desc: "收款 DN-0001 代缴增值税 · Lotus Garment", amt: 860 },
  { e: 18, date: "2026-11-28", no: "GJ-0003", desc: "2026 年 11 月实发工资", amt: -4865.5 },
  { e: 19, date: "2026-11-28", no: "GJ-0004", desc: "ABA 月度账户及代发工资手续费", amt: -12 },
];
const BANK_BAL_1130 = BLE.reduce((s, b) => s + b.amt, 0);   // 41,369.00

// 银行账户（BC 表 270 Bank Account；页面 371 清单 / 370 卡片）。ABA Bank = 后端演示账套 bank_account（编号 ABA Bank，过账组 BANK → 科目 1002，币种空 = 本币 USD）。
// 余额 / 余额（本币）= 银行账户分类账分录合计（FlowField），11-30 = 41,369.00。上次对账单编号 = 1：BC 新建银行对账时就写回银行账户（Bank Acc. Reconciliation 表 SetLastStatementNoInBankAccount），
// 对账单 1 还没过账，所以上次对账单余额还是 0.00；上次付款对账单编号 = 2（付款对账日记账，对账单 2）。银行账号、SWIFT 代码等通信 / 转账字段是设计样张，后端还没有这些字段。
// ABA-THB 是设计样张（sample: true）：后端演示账套没有泰铢账户，也没有 BANK-THB 过账组和科目，没有分录。
const BANK_PG = { BANK: "1002", "BANK-THB": "1003" };   // 银行账户过账组 → 科目；1003 只是样张，科目表里没有
const BANK_ACCTS = [
  { no: "ABA Bank", name: "ABA Bank", searchName: "ABA BANK", bankBranchNo: "", bankAccNo: "000 123 456", minBal: 0, ourContact: "", blocked: "否",
    sepaDd: "", ctMsgNos: "", ddMsgNos: "", creditorNo: "", clearStd: "", clearCode: "", defaultForCur: "否", icEnable: "否", modified: "2026-11-02",
    disableAutoMatch: "否", disableRecOpt: "否", tolType: "百分比", tolValue: 0,
    address: "Preah Norodom Blvd", address2: "", postCode: "120102", city: "金边", country: "KH", phone: "", mobile: "", contact: "", fax: "", email: "", homePage: "www.ababank.com",
    curCode: "", cur: "USD", postingGroup: "BANK", lastCheckNo: "", transitNo: "", lastStmtNo: "1", lastPmtStmtNo: "2", pmtRecNos: "", balLastStmt: 0,
    swift: "ABAAKHPP", iban: "", importFormat: "ABA-CSV", exportFormat: "", entries: BLE, openRec: "1", openPmtRec: "2" },
  { no: "ABA-THB", name: "ABA Bank（泰铢）", searchName: "ABA BANK（泰铢）", bankBranchNo: "", bankAccNo: "000 123 789", minBal: 0, ourContact: "", blocked: "否",
    sepaDd: "", ctMsgNos: "", ddMsgNos: "", creditorNo: "", clearStd: "", clearCode: "", defaultForCur: "是", icEnable: "否", modified: "2026-11-02",
    disableAutoMatch: "否", disableRecOpt: "否", tolType: "百分比", tolValue: 0,
    address: "Preah Norodom Blvd", address2: "", postCode: "120102", city: "金边", country: "KH", phone: "", mobile: "", contact: "", fax: "", email: "", homePage: "www.ababank.com",
    curCode: "THB", cur: "THB", postingGroup: "BANK-THB", lastCheckNo: "", transitNo: "", lastStmtNo: "", lastPmtStmtNo: "", pmtRecNos: "", balLastStmt: 0,
    swift: "ABAAKHPP", iban: "", importFormat: "ABA-CSV", exportFormat: "", entries: [], sample: true },
];
BANK_ACCTS.forEach(b => { b.balance = +b.entries.reduce((s, e) => s + e.amt, 0).toFixed(2); b.balanceLcy = b.balance; b.glNo = BANK_PG[b.postingGroup]; });   // 样张没有外币分录，余额（本币）= 余额
const bankByNo = no => BANK_ACCTS.find(b => b.no === no);

// ABA 11 月对账单（对账单 1，2026-11-30），银行那边的写法
const STMT1 = [
  { l: 1, date: "2026-11-02", text: "CAPITAL INJECTION MINGDA PARTNERS", amt: 40000 },
  { l: 2, date: "2026-11-03", text: "TRF TO SOK DARA RENT NOV", amt: -1800 },
  { l: 3, date: "2026-11-10", text: "TRF FROM SOVANN CONSTRUCTION VAT OCT", amt: 1250 },
  { l: 4, date: "2026-11-12", text: "GDT TAX PAYMENT K001-910000002", amt: -1250 },
  { l: 5, date: "2026-11-14", text: "TT RIVERSIDE BOUTIQUE HOTEL INV SI-005 LESS CHG", amt: 3627 },
  { l: 6, date: "2026-11-18", text: "TRF FROM MEKONG AGRO TRADING", amt: 880 },
  { l: 7, date: "2026-11-18", text: "TRF FROM SOVANN CONSTRUCTION PART PMT", amt: 400 },
  { l: 8, date: "2026-11-20", text: "EDC BILL PAYMENT 2026-11-04471", amt: -374 },
  { l: 9, date: "2026-11-20", text: "TRF TO LUCKY OFFICE SUPPLY", amt: -203.5 },
  { l: 10, date: "2026-11-20", text: "GDT TAX PAYMENT K001-910000003", amt: -860 },
  { l: 11, date: "2026-11-21", text: "TRF TO MALIS RESTAURANT", amt: -132 },
  { l: 12, date: "2026-11-25", text: "SWIFT IN SIAM RETAIL HOLDINGS THB120000", amt: 3480 },
  { l: 13, date: "2026-11-26", text: "SWIFT OUT BANGKOK CLOUD IT SERVICES", amt: -516 },
  { l: 14, date: "2026-11-27", text: "TT RIVERSIDE BOUTIQUE HOTEL DEC RETAINER", amt: 1650 },
  { l: 15, date: "2026-11-27", text: "TRF FROM LOTUS GARMENT DN-0001", amt: 860 },
  { l: 16, date: "2026-11-28", text: "PAYROLL NOV 2026 5 STAFF", amt: -4865.5 },
  { l: 17, date: "2026-11-28", text: "MONTHLY FEE + PAYROLL UPLOAD FEE", amt: -12 },
  { l: 18, date: "2026-11-30", text: "INTEREST CREDIT NOV", amt: 3.42 },
  { l: 19, date: "2026-11-30", text: "SMS ALERT FEE NOV", amt: -1 },
];
const STMT1_END = 42136.42;

// ABA 12 月第一周流水（付款对账日记账，对账单 2，2026-12-07）
const STMT2 = [
  { l: 1, date: "2026-12-01", text: "IBFT SOPHEA LIM 25112026", amt: -765, conf: "high", acct: ["银行账户", "ABA Bank"], docs: "PY-0005（分录 15）", applied: -765, rel: "Sophea Lim" },
  { l: 2, date: "2026-12-01", text: "TRF FROM SOVANN CONSTRUCTION CO LTD REF SI-002", amt: 480, conf: "high", acct: ["客户", "C00120"], docs: "PSI-0002", applied: 480, rel: "Sovann Construction Co., Ltd." },
  { l: 3, date: "2026-12-02", text: "LOTUS GARMENT SUPPLIES PMT NOV", amt: 880, conf: "med", acct: ["客户", "C00130"], docs: "PSI-0003", applied: 880, rel: "Lotus Garment Supplies Co., Ltd." },
  { l: 4, date: "2026-12-04", text: "ABA SERVICE CHARGE SWIFT IN", amt: -1.5, conf: "map", acct: ["总账科目", "660305"], docs: "", applied: -1.5, rel: "" },
  { l: 5, date: "2026-12-05", text: "CASH DEPOSIT BR 012", amt: 250, conf: "none", acct: ["", ""], docs: "", applied: 0, rel: "" },
  { l: 6, date: "2026-12-06", text: "MEKONG AGRO TRADING DEC ADVANCE", amt: 400, conf: "low", acct: ["客户", "C00110"], docs: "", applied: 0, rel: "Mekong Agro Trading Co., Ltd." },
];

// 共用：按币种的小数位、日期比较
var money = (n, cur) => fmt(n, cur === "KHR" ? 0 : 2);   // var：银行账户清单（page-list.html?l=banks）同时加载 js/list.js，那里也有 money
const isOverdue = (due, rem) => rem !== 0 && due < FIRM.workDate;

// 维度（BC Dimension 348 / Dimension Value 349）：演示账套只有一个维度 部门 = 全局维度 1（总账设置），快捷维度 1 = 部门，2–8 没设
const FIRM_DIMS = {
  dims: { DEPARTMENT: { name: "部门", values: [["AUDIT", "审计"], ["BOOKKEEPING", "记账"], ["TAX", "税务"]] } },
  globals: ["DEPARTMENT", ""],
  shortcuts: ["DEPARTMENT", "", "", "", "", "", "", ""],
  // 默认维度（BC Default Dimension 352）：演示账套没有，下面两条是采购发票 PI-0008 的设计样张。vp = Value Posting："" / mandatory / same / nocode
  defaults: [
    { t: "vend", no: "V00160", dim: "DEPARTMENT", val: "BOOKKEEPING", vp: "" },
    { t: "gl", no: "660204", dim: "DEPARTMENT", val: "", vp: "mandatory" },
  ],
  combos: [], valueCombos: [],
};

// 样张数据（草稿，给集成用）：销售贷项通知单、销售退货单 / 已过账退货收货单、催款单、财务费用通知单。
// 依赖 data/invoices.js（TODAY、withVat、POSTED）。客户、发票、收款和现有样张一致；今天 = 2026-11-22。
// 编号：贷项通知单 草稿 SCR-… / 已过账 SCM-…；退货单 SRO-… / 已过账退货收货单 PRR-…；催款单 RM-… / 已发出 IRM-…；财务费用通知单 FCM-… / 已发出 IFCM-…
// 注意：list-invoices.js 的 memoSeq 要从 3 改成 4（SCM-003 已被这里的退货贷项通知单占用）。

// ---------- 设置（初始设置时加的样张数据，不写死在代码里）----------
// 催款条件（BC 表 292 Reminder Terms，页面 431 / 837）+ 催款级别（表 293，页面 432）
const REMINDER_TERMS = [
  { code: "标准", desc: "标准催款（3 级）", maxNo: 3, postInterest: true, postAddFee: true, postAddFeePerLine: false, minAmt: 10,
    levels: [   // 级别, 宽限期, 到期日计算, 计算利息, 附加费（本币）, 每行附加费（本币）
      { no: 1, grace: "5天", dueCalc: "7天", calcInterest: false, addFee: 5, feePerLine: 0 },
      { no: 2, grace: "3天", dueCalc: "7天", calcInterest: true, addFee: 15, feePerLine: 0 },
      { no: 3, grace: "3天", dueCalc: "7天", calcInterest: true, addFee: 30, feePerLine: 0 },
    ] },
];
// 财务费用条件（BC 表 5，页面 6 / 494）。客户卡片上已有选项“1.5%”；样张需要把 C10010、C10100 的“财务费用条件代码”设成 1.5%（现在是空）
const FIN_CHARGE_TERMS = [
  { code: "1.5%", desc: "逾期月息 1.5%", interestRate: 1.5, interestPeriodDays: 30, method: "日均余额", calc: "未结分录", grace: "5天", dueCalc: "14天",
    minAmt: 1, addFee: 0, postInterest: true, postAddFee: true, lineDesc: "%1 的财务费用（%4%，%5 天）", detailedLines: true },
];
const RETURN_REASONS = [["损坏", "损坏"], ["错发", "错发"], ["质量", "质量问题"]];   // BC 表 6635 Return Reason

// ---------- 销售贷项通知单 ----------
// 未过账（BC Sales Header，单据类型 = 贷项通知单）：编号, 过账日期, 客户, 币种, 金额, 税率, 状态, 外部单据编号, 联系人, 核销单据编号, 过账说明, 指派的用户 ID
const CM_DRAFTS = [
  ["SCR-0004", "2026-11-22", "Angkor Build Co., Ltd.", "USD", 900, 0.1, "open", "", "李经理", "PSI-0108", "门窗 2 套损坏", "Sokha Chan"],
  ["SCR-0005", "2026-11-20", "Bangkok Office Mart", "THB", 1500, 0, "released", "BOM-CN-12", "Somchai P.", "PSI-0105", "办公家具价格折让", "Dara Kim"],
  ["SCR-0006", "2026-11-21", "金边建材贸易", "KHR", 200000, 0.1, "pending", "JB-CN-07", "王建华", "PSI-0110", "钢筋短重", "Sokha Chan"],
].map(([no, date, cust, cur, amt, rate, st, ref, contact, applies, memo, assignee]) =>
  ({ no, date, due: date, cust, cur, amt, rate, gross: withVat(amt, rate, cur), st, ref, contact, applies, memo, assignee, loc: "金边仓" }));   // 贷项通知单到期日 = 单据日期（BC 默认）

// 已过账（BC Sales Cr.Memo Header）：编号, 原单据编号（预分配编号 / 退货单号）, 过账日期, 客户, 币种, 金额, 税率, 剩余金额, 更正, 核销单据编号, 过账说明, 已打印次数, 固定状态
const CM_POSTED = [
  ["SCM-001", "SCR-0001", "2026-10-02", "Mekong Trading", "USD", 900, 0.1, 0, true, "PSI-0098", "取消 PSI-0098", 0],
  ["SCM-002", "SCR-0002", "2026-11-16", "Bangkok Office Mart", "THB", 15000, 0, 0, true, "PSI-0099", "更正 PSI-0099（改为 PSI-0120）", 0],
  ["SCM-003", "SRO-0001", "2026-11-08", "Phnom Penh Fresh Mart", "USD", 1850, 0.1, 2035, false, "", "退货：冷柜（双门）1 台", 1],
].map(([no, src, date, cust, cur, amt, rate, rem, corrective, applies, memo, printed, fixed]) => {
  const gross = withVat(amt, rate, cur);
  return { no, src, date, due: date, cust, cur, amt, rate, gross, rem, corrective, applies, memo, printed, loc: "金边仓",
    st: fixed || (rem === 0 ? "paid" : rem < gross ? "partial" : "unpaid") };
});

// ---------- 销售退货单 / 已过账退货收货单 ----------
// 未过账（BC Sales Header，单据类型 = 退货单）：编号, 单据日期, 客户, 币种, 金额, 税率, 状态, 外部单据编号, 核销单据编号, 过账说明, 指派的用户 ID, 已收货（全部收货未开票）
const RO_DRAFTS = [
  ["SRO-0002", "2026-11-19", "Angkor Build Co., Ltd.", "USD", 530, 0.1, "released", "RMA-0457", "PSI-0108", "铝型材错发", "Sokha Chan", true],
  ["SRO-0003", "2026-11-21", "Phnom Penh Fresh Mart", "USD", 240, 0.1, "open", "", "PSI-0111", "冷柜配件质量问题", "Dara Kim", false],
  ["SRO-0004", "2026-11-22", "Bangkok Office Mart", "THB", 4300, 0, "pending", "BOM-RMA-3", "", "打印机运输损坏", "Dara Kim", false],
].map(([no, date, cust, cur, amt, rate, st, ref, applies, memo, assignee, received]) =>
  ({ no, date, cust, cur, amt, rate, gross: withVat(amt, rate, cur), st, ref, applies, memo, assignee, received, loc: "金边仓" }));
// 已过账退货收货单（BC Return Receipt Header）：编号, 过账日期, 客户, 币种, 退货单号, 已打印次数, 已开票（贷项通知单号）
const RR_POSTED = [
  ["PRR-0001", "2026-11-08", "Phnom Penh Fresh Mart", "USD", "SRO-0001", 1, "SCM-003"],
  ["PRR-0002", "2026-11-20", "Angkor Build Co., Ltd.", "USD", "SRO-0002", 0, ""],
].map(([no, date, cust, cur, order, printed, memoNo]) => ({ no, date, cust, cur, order, printed, memoNo, loc: "金边仓", st: memoNo ? "invoiced" : "received" }));

// ---------- 催款单 ----------
// 未发出（BC Reminder Header）：编号, 过账日期, 客户, 币种, 催款级别, 剩余金额, 附加费, 到期日, 指派的用户 ID
const RM_DRAFTS = [
  ["RM-0003", "2026-11-22", "Angkor Build Co., Ltd.", "USD", 2, 3520, 15, "2026-11-29", "Sokha Chan"],
  ["RM-0004", "2026-11-22", "金边建材贸易", "KHR", 1, 2010000, 20500, "2026-11-29", "Sokha Chan"],
].map(([no, date, cust, cur, level, rem, fee, due, assignee]) => ({ no, date, cust, cur, level, rem, fee, interest: 0, due, assignee, terms: "标准" }));
// 已发出（BC Issued Reminder Header）：编号, 预分配编号, 过账日期, 客户, 币种, 催款级别, 剩余金额, 附加费, 到期日, 已取消, 已打印次数
const RM_ISSUED = [
  ["IRM-0001", "RM-0001", "2026-11-10", "Angkor Build Co., Ltd.", "USD", 1, 3520, 5, "2026-11-17", false, 1],
  ["IRM-0002", "RM-0002", "2026-11-17", "金边建材贸易", "KHR", 1, 2010000, 20500, "2026-11-24", true, 1],   // 11-18 取消：客户承诺 11-30 付款
].map(([no, src, date, cust, cur, level, rem, fee, due, canceled, printed]) =>
  ({ no, src, date, cust, cur, level, rem, fee, interest: 0, due, printed, terms: "标准", st: canceled ? "canceled" : "issued" }));

// ---------- 财务费用通知单 ----------
// 未发出（BC Finance Charge Memo Header）：编号, 过账日期, 客户, 币种, 利息金额, 附加费, 到期日, 指派的用户 ID
const FC_DRAFTS = [
  ["FCM-0002", "2026-11-22", "Angkor Build Co., Ltd.", "USD", 35.2, 0, "2026-12-06", "Sokha Chan"],   // PSI-0101：3,520.00 × 1.5% × 20 / 30
].map(([no, date, cust, cur, interest, fee, due, assignee]) => ({ no, date, cust, cur, interest, fee, due, assignee, terms: "1.5%" }));
const FC_ISSUED = [
  // PSI-0103：11-12～11-15 余额 4,510,000 × 4 天 + 11-16～11-20 余额 2,010,000 × 5 天 = 28,090,000；× 1.5% ÷ 30 = 14,045
  ["IFCM-0001", "FCM-0001", "2026-11-20", "金边建材贸易", "KHR", 14045, 0, "2026-12-04", false, 1],
].map(([no, src, date, cust, cur, interest, fee, due, canceled, printed]) => ({ no, src, date, cust, cur, interest, fee, due, printed, terms: "1.5%", st: canceled ? "canceled" : "issued" }));

// ---------- 单据页样张（表头 + 行）----------
// 贷项通知单行：类型, 编号, 描述, 仓库 / 地点, 数量, 单位, 单价, 折扣%, 税, 退货原因代码, 部门, 项目, 原物品分类账分录（Appl.-from Item Entry）
// 退货单行：类型, 编号, 描述, 退货原因代码, 仓库 / 地点, 数量, 单位, 单价, 折扣%, 税, 本次退货收货数量, 已退货收货数量, 本次开票数量, 已开票数量
// 催款单 / 财务费用通知单行：类型, 编号, 单据类型, 单据编号, 到期日, 描述, 原始金额, 剩余金额, 金额, 行类型, 催款级别
const DOC_SAMPLES_B = {
  // 从已过账发票 PSI-0108 点“开贷项通知单”生成（BC Create Corrective Credit Memo）：行从发票复制，核销单据 = 发票 PSI-0108；用户把数量改成 2，原因“损坏”，删掉铝型材那行
  "SCR-0004": { kind: "cm", status: "open", head: { cust: "Angkor Build Co., Ltd.", contact: "李经理", yourRef: "", postDate: "2026-11-22", docDate: "2026-11-22", due: "2026-11-22",
      ext: "", salesperson: "Sokha Chan", assignee: "Sokha Chan", appliesType: "发票", appliesNo: "PSI-0108", appliesId: "", workDesc: "", memo: "门窗 2 套损坏",
      cur: "USD", rate: "", bank: "ABA 美元户", shipDate: "2026-11-22", inclVat: "", vatRegNo: "K001-901234567", vatBusGroup: "国内", terms: "30 天", method: "银行转账",
      dept: "工程部", project: "P-2026-018 金边 B 工地", pmtDiscPct: "", pmtDiscDate: "", location: "金边仓", reason: "损坏", billTo: "Angkor Build Co., Ltd. · 金边 Norodom 大道 88 号", billContact: "李经理" },
    lines: [["物品", "IT-1001", "门窗（铝合金）", "金边仓", 2, "套", 450, 0, "10%", "损坏", "工程部", "P-2026-018 金边 B 工地", "PSI-0108 的物品分录"]] },
  // 退货单 SRO-0003 开票后生成的已过账贷项通知单（剩余 2,035.00，没有核销：PSI-0102 已收清，等退款或抵下一张发票）
  "SCM-003": { kind: "cm", posted: true, status: "unpaid", head: { cust: "Phnom Penh Fresh Mart", contact: "Chan Vanna", yourRef: "", postDate: "2026-11-08", docDate: "2026-11-08", due: "2026-11-08",
      ext: "PPFM-R-11", salesperson: "Dara Kim", preAssigned: "", returnOrder: "SRO-0001", cancelled: false, corrective: false, printed: 1, memo: "退货：冷柜（双门）1 台",
      cur: "USD", bank: "ABA 美元户", location: "金边仓", appliesType: "", appliesNo: "", method: "银行转账", dept: "门店", project: "",
      shipTo: "Phnom Penh Fresh Mart · Monivong Blvd 12 号", billTo: "Phnom Penh Fresh Mart", agent: "", service: "", tracking: "" },
    lines: [["物品", "IT-3002", "冷柜（双门）", "金边仓", 1, "台", 1850, 0, "10%", "质量", "门店", "", "PSI-0102 的物品分录"]] },
  // 已发布、已全部收货、还没开票：过账只剩“开票”
  "SRO-0002": { kind: "ro", status: "released", head: { cust: "Angkor Build Co., Ltd.", contact: "李经理", docDate: "2026-11-19", postDate: "2026-11-22", orderDate: "2026-11-19",
      ext: "RMA-0457", yourRef: "", salesperson: "Sokha Chan", assignee: "Sokha Chan", memo: "铝型材错发",
      cur: "USD", bank: "ABA 美元户", inclVat: "", terms: "30 天", method: "银行转账", shipDate: "2026-11-19", appliesType: "发票", appliesNo: "PSI-0108", appliesId: "",
      vatRegNo: "K001-901234567", vatBusGroup: "国内", dept: "工程部", project: "P-2026-018 金边 B 工地",
      location: "金边仓", shipTo: "金边 · 7 月堡区 B 工地", billTo: "Angkor Build Co., Ltd.", agent: "自提", service: "", tracking: "" },
    lines: [["物品", "IT-1002", "铝型材", "错发", "金边仓", 10, "米", 53, 0, "10%", 0, 10, 10, 0]] },
  "PRR-0002": { kind: "rr", posted: true, status: "received", head: { cust: "Angkor Build Co., Ltd.", contact: "李经理", postDate: "2026-11-20", docDate: "2026-11-20", returnOrder: "SRO-0002",
      ext: "RMA-0457", salesperson: "Sokha Chan", printed: 0, billToCust: "C10010", billTo: "Angkor Build Co., Ltd.", dept: "工程部", project: "P-2026-018 金边 B 工地",
      shipTo: "金边 · 7 月堡区 B 工地", location: "金边仓", shipMethod: "自提", agent: "自提", tracking: "", shipDate: "2026-11-20" },
    lines: [["物品", "IT-1002", "铝型材", "错发", "金边仓", 10, "米", 0, 10, "2026-11-20"]] },   // 类型, 编号, 描述, 退货原因代码, 仓库 / 地点, 数量, 单位, 已开票数量, 已收货未开票数量, 发货日期
  // 第 2 级：上一张 IRM-0001（第 1 级）到期 11-17，宽限 3 天 → 11-20 以后可以催第 2 次
  "RM-0003": { kind: "rm", status: "open", head: { cust: "Angkor Build Co., Ltd.", custNo: "C10010", address: "No. 45, Street 271", address2: "", postCode: "120101", city: "Phnom Penh",
      contact: "Sok Dara", phone: "+855 23 880 110", mobile: "+855 12 880 110", email: "ap@angkorbuild.com.kh", yourRef: "", postDate: "2026-11-22", docDate: "2026-11-22",
      level: 2, useHeaderLevel: "", assignee: "Sokha Chan", terms: "标准", finTerms: "", due: "2026-11-29", cur: "USD", bank: "ABA 美元户", dept: "", project: "" },
    lines: [
      ["", "", "", "", "", "截至 2026-11-22，以下款项已逾期，请尽快付款。", "", "", "", "开头文本", ""],
      ["客户分类账分录", "", "发票", "PSI-0101", "2026-11-02", "10 月工程材料", 3520, 3520, 0, "催款单行", 2],
      ["科目", "6051", "", "", "", "第 2 次催款附加费", "", "", 15, "附加费", ""],
      ["", "", "", "", "", "未到期的款项（供参考）：", "", "", "", "未到期", ""],
      ["客户分类账分录", "", "发票", "PSI-0108", "2026-12-02", "11 月工程材料", 7865, 1715, 0, "未到期", ""],
      ["", "", "", "", "", "如已付款，请忽略本催款单。", "", "", "", "结尾文本", ""],
    ] },
  "IRM-0001": { kind: "rm", posted: true, status: "issued", head: { cust: "Angkor Build Co., Ltd.", custNo: "C10010", address: "No. 45, Street 271", address2: "", postCode: "120101", city: "Phnom Penh",
      contact: "Sok Dara", phone: "+855 23 880 110", mobile: "+855 12 880 110", email: "ap@angkorbuild.com.kh", yourRef: "", postDate: "2026-11-10", docDate: "2026-11-10",
      preAssigned: "RM-0001", level: 1, printed: 1, canceled: false, terms: "标准", finTerms: "", due: "2026-11-17", cur: "USD", bank: "ABA 美元户", dept: "", project: "" },
    lines: [
      ["", "", "", "", "", "截至 2026-11-10，以下款项已逾期，请尽快付款。", "", "", "", "开头文本", ""],
      ["客户分类账分录", "", "发票", "PSI-0101", "2026-11-02", "10 月工程材料", 3520, 3520, 0, "催款单行", 1],
      ["科目", "6051", "", "", "", "催款附加费", "", "", 5, "附加费", ""],
      ["", "", "", "", "", "如已付款，请忽略本催款单。", "", "", "", "结尾文本", ""],
    ] },
  "FCM-0002": { kind: "fc", status: "open", head: { cust: "Angkor Build Co., Ltd.", custNo: "C10010", address: "No. 45, Street 271", address2: "", postCode: "120101", city: "Phnom Penh",
      contact: "Sok Dara", phone: "+855 23 880 110", mobile: "+855 12 880 110", email: "ap@angkorbuild.com.kh", yourRef: "", postDate: "2026-11-22", docDate: "2026-11-22",
      assignee: "Sokha Chan", finTerms: "1.5%", due: "2026-12-06", cur: "USD", bank: "ABA 美元户", dept: "", project: "", custPg: "国内" },
    lines: [
      ["", "", "", "", "", "逾期款项按月息 1.5% 计财务费用：", "", "", "", "", ""],
      ["客户分类账分录", "", "发票", "PSI-0101", "2026-11-02", "PSI-0101 的财务费用（1.5%，20 天）", 3520, 3520, 35.2, "", ""],
    ] },
  "IFCM-0001": { kind: "fc", posted: true, status: "issued", head: { cust: "金边建材贸易", custNo: "C10100", address: "Russian Blvd 2010", address2: "", postCode: "", city: "Phnom Penh",
      contact: "王建华", phone: "+855 23 666 100", mobile: "+855 11 666 100", email: "jcjc@pp-building.com.kh", yourRef: "", postDate: "2026-11-20", docDate: "2026-11-20",
      preAssigned: "FCM-0001", printed: 1, canceled: false, finTerms: "1.5%", due: "2026-12-04", cur: "KHR", bank: "ACLEDA 瑞尔户", dept: "", project: "", custPg: "国内" },
    lines: [
      ["", "", "", "", "", "逾期款项按月息 1.5% 计财务费用：", "", "", "", "", ""],
      ["客户分类账分录", "", "发票", "PSI-0103", "2026-11-11", "PSI-0103 的财务费用（1.5%，9 天，日均余额）", 4510000, 2010000, 14045, "", ""],
    ] },
};

// 客户分类账的分录（SCM-003、IRM-0001、IRM-0002 和它的取消、IFCM-0001）在 data/ledger.js 的 CLE_B。

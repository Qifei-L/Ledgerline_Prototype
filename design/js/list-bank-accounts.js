// 列表配置：银行账户（BC 页面 371 Bank Account List）。打开：page-list.html?l=banks（明达会计师事务所样张，数据 data/firm.js 的 BANK_ACCTS）。共用函数在 js/bank-account.js。
// 默认显示的列 = BC 页面 371 默认可见的列：编号、名称、电话号码、联系人、余额、余额（本币）（银行账户链接状态只在启用银行对账单服务时显示，不放）；
// 另外按业主要求默认显示银行账号、币种代码（BC 里这两列 Visible = false）。BC 里其它 Visible = false 的列放在列设置（hide: true）。
// 上次对账单编号、上次对账单余额：BC 371 没有这两列（只在卡片的“过账”选项卡），按业主要求作为可选列（默认不显示）；上次对账单日期在银行账户表里没有（在银行账户对账单表 275），不放。
const blDd = (label, items) => `<span class="dd"><button class="btn outline" data-more-acts>${label}<i data-i="down"></i></button><div class="menu" hidden>${items}</div></span>`;
const LIST = {
  key: "银行账户", unit: "个", selSum: "balanceLcy", keepActs: true,
  chips: [["cur", "币种"], ["postingGroup", "银行账户过账组"]],
  searchKeys: ["no", "name", "searchName", "bankAccNo", "contact", "phone"],
  open: no => { location.href = "page-bank-account-card.html?no=" + encodeURIComponent(no); },
  emptyFb: "选中一个银行账户，看按月收付、最近的分录和对账情况",
  pages: { all: { label: "全部", rows: BANK_ACCTS,
    st: {}, stFilter: {},
    cols: [{ k: "no", title: "编号", width: 72, lock: true }, { k: "name", title: "名称", width: 170, lock: true }, { k: "bankAccNo", title: "银行账号", width: 96 }, { k: "curCode", title: "币种代码", width: 64 },
      { k: "phone", title: "电话号码", width: 100 }, { k: "contact", title: "联系人", width: 76 },
      { k: "balance", title: "余额", width: 96, num: true }, { k: "balanceLcy", title: "余额（本币）", width: 96, num: true, cur: "USD" },
      // BC 里默认不显示（Visible = false）的列
      { k: "postCode", title: "邮政编码", width: 72, hide: true }, { k: "country", title: "国家/地区代码", width: 84, hide: true }, { k: "fax", title: "传真号码", width: 88, hide: true },
      { k: "balanceAtDate", title: "截至日期余额", width: 96, num: true, hide: true }, { k: "balanceAtDateLcy", title: "截至日期余额（本币）", width: 120, num: true, cur: "USD", hide: true },
      { k: "swift", title: "SWIFT 代码", width: 84, hide: true }, { k: "iban", title: "IBAN", width: 120, hide: true }, { k: "ourContact", title: "我方联系人代码", width: 96, hide: true },
      { k: "postingGroup", title: "银行账户过账组", width: 96, hide: true }, { k: "language", title: "语言代码", width: 64, hide: true }, { k: "formatRegion", title: "格式区域", width: 64, hide: true },
      { k: "searchName", title: "搜索名称", width: 140, hide: true },
      // BC 371 没有、业主要的可选列
      { k: "lastStmtNo", title: "上次对账单编号", width: 96, hide: true }, { k: "balLastStmt", title: "上次对账单余额", width: 100, num: true, hide: true }],
    // 动作栏：新建 / 修改 / 删除（修改 = 打开卡片，同物品、客户清单），分录（银行账户分类账分录，页面 372）、统计（页面 375）、对账单（页面 389）；
    // 银行对账：BC 371 没有（在银行对账清单，页面 388），业主要放；报表 ▾ = BC 371 的 area(reporting)。⋯ = BC 371 的“银行账户”组（Promoted）其余动作
    acts: `<button class="btn outline" data-ls="new"><i data-i="plus"></i>新建</button><button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="delete">删除</button>`
      + `<button class="btn outline" data-ls="entries">分录</button><button class="btn outline" data-ls="stats">统计</button><button class="btn outline" data-ls="stmts">对账单</button>`
      + `<button class="btn outline" data-ls="reconcile">银行对账</button>` + blDd("报表", BANK_REPORTS.map(([a, t]) => `<button data-ls="rep:${a}">${t}</button>`).join("")),
    more: [["dimsSingle", "维度 - 单个"], ["dimsMulti", "维度 - 多个"], ["comments", "备注"], ["contactCard", "联系人"], ["bankBal", "余额"], ["checkEntries", "支票分类账分录"], ["email", "发送电子邮件"]],
    bulk: [], sums: ["balanceLcy"] } },
  actText: { stmts: "对账单", reconcile: "银行对账", dimsSingle: "维度 - 单个", dimsMulti: "维度 - 多个", comments: "备注", contactCard: "联系人", bankBal: "余额", checkEntries: "支票分类账分录", email: "发送电子邮件" },
  cell(b, td) { if (td("name") && b.sample) td("name").insertAdjacentHTML("beforeend", ` <span class="badge draft">样张</span>`); },
  factbox: b => ({ title: `${b.no} · ${b.name}`, html: bankFb(b) }),
  onAct(act, picked) {
    const b = picked[0], need = () => { if (!b) toast("先选一个银行账户", true); return !b; };
    if (act === "new") { location.href = "page-bank-account-card.html?new=1"; return true; }
    if (act === "edit") { if (!need()) location.href = "page-bank-account-card.html?edit=1&no=" + encodeURIComponent(b.no); return true; }
    if (act === "delete") { if (!need()) bankDelete(b); return true; }
    if (act === "entries") { if (!need()) bankEntriesDlg(b); return true; }
    if (act === "stats") { if (!need()) bankStatsDlg(b); return true; }
    if (act === "reconcile") { if (!need()) bankReconcile(b); return true; }
    if (act === "stmts") { location.href = navTodo("现金管理", "银行对账单"); return true; }   // 银行账户对账单清单（页面 389）还没设计
    if (act.startsWith("rep:")) { bankReport(act.slice(4), b); return true; }
  },
};
BANK_ACCTS.forEach(b => { b.balanceAtDate = b.balance; b.balanceAtDateLcy = b.balanceLcy; b.language = b.language || ""; b.formatRegion = b.formatRegion || ""; });   // 截至日期余额 = 没设日期筛选时同余额
document.addEventListener("click", e => { const a = e.target.closest("#fb3Body [data-bk='entries']"); if (a) { e.preventDefault(); const b = BANK_ACCTS.find(x => x.no === $("fb3T").textContent.split(" · ")[0]); if (b) bankEntriesDlg(b); } });

// 信息栏小块（报价 / 订单 / 框架订单 / 发货单共用）。照 BC 的 FactBox：
//   客户统计 = Customer Statistics FactBox（页面 9082）· 客户详细信息 = Customer Details FactBox（页面 9084）
//   销售历史 = Sales Hist. Sell-to FactBox（页面 9080）· 这一行 = Sales Line FactBox（页面 9087）
// 数据：data/invoices.js 的 POSTED（有就用）、data/customers.js 的 CUST_MASTER（有就用）、data/documents-A.js。
const aFmt = (n, cur = "USD") => typeof fmt === "function" ? fmt(n, cur === "KHR" ? 0 : 2) : n.toLocaleString("en-US", { minimumFractionDigits: cur === "KHR" ? 0 : 2, maximumFractionDigits: cur === "KHR" ? 0 : 2 });
const aKv = (k, v, style = "") => `<div class="kv"><span class="muted">${k}</span><span class="num" ${style ? `style="${style}"` : ""}>${v}</span></div>`;
const aSum = (list, f) => list.reduce((s, i) => s + f(i), 0);

// 客户统计（本币）：余额、未结订单、已发货未开票、逾期、信用额度
function aCustStats(custNo) {
  const name = aCustName(custNo), m = typeof CUST_MASTER !== "undefined" ? CUST_MASTER[custNo] : null;
  const posted = typeof POSTED !== "undefined" ? POSTED.filter(i => i.cust === name && i.st !== "cancelled" && i.st !== "corrected") : [];
  const bal = aSum(posted, i => aLcy(i.open, i.cur)), overdue = aSum(posted.filter(i => i.st === "overdue"), i => aLcy(i.open, i.cur));
  const ord = ORDERS.filter(o => o.custNo === custNo), outOrd = aSum(ord, o => aLcy(o.gross, o.cur) - o.sni), sni = aSum(ord, o => o.sni);
  return `<div class="fs"><h5>客户统计 · ${custNo}</h5>${aKv("余额（本币）", aFmt(bal))}${aKv("未结订单（本币）", aFmt(outOrd))}${aKv("已发货未开票（本币）", aFmt(sni))}
    ${aKv("合计（本币）", `<b>${aFmt(bal + outOrd + sni)}</b>`)}${m ? aKv("信用额度（本币）", m.creditLimit ? aFmt(m.creditLimit) : "不限") : ""}
    ${overdue ? aKv("逾期金额（本币）", aFmt(overdue), "color:var(--danger)") : ""}</div>`;
}
// 客户详细信息：电话、邮件、联系人、付款条件
function aCustDetails(custNo) {
  const m = typeof CUST_MASTER !== "undefined" ? CUST_MASTER[custNo] : null;
  if (!m) return `<div class="fs"><h5>客户详细信息</h5><div class="kv"><span>${custNo}</span><span>${aCustName(custNo)}</span></div></div>`;
  return `<div class="fs"><h5>客户详细信息</h5><div class="kv"><span>${custNo}</span><span>${aCustName(custNo)}</span></div>
    ${aKv("电话", m.phone)}${aKv("电子邮件", m.email)}${aKv("联系人", m.contact)}${aKv("付款条件", m.terms)}</div>`;
}
// 销售历史：这个客户各种单据的张数（点数字打开对应清单，样张先不做）
function aSalesHist(custNo) {
  const name = aCustName(custNo), n = (arr, f = () => true) => arr.filter(i => i.custNo === custNo && f(i)).length;
  const inv = typeof DRAFTS !== "undefined" ? DRAFTS.filter(i => i.cust === name).length : 0, pinv = typeof POSTED !== "undefined" ? POSTED.filter(i => i.cust === name).length : 0;
  const row = (k, v) => `<div class="kv"><span class="muted">${k}</span><span class="num">${v ? `<a class="lk" href="#">${v}</a>` : 0}</span></div>`;
  return `<div class="fs"><h5>销售历史 · ${custNo}</h5>${row("报价", n(QUOTES))}${row("框架订单", n(BLANKETS))}${row("订单", n(ORDERS))}${row("发票", inv)}
    ${row("已过账发货单", n(SHIPMENTS, s => s.st !== "undone"))}${row("已过账发票", pinv)}</div>`;
}
// 这一行的物品（单据页选中一行时）：库存、单价；ITEMS 在 js/list-invoices.js（物品清单做好后换成物品表）
function aLineItem(itemNo) {
  const it = typeof ITEMS !== "undefined" && ITEMS.find(i => i.no === itemNo);
  return `<div class="fs"><h5>这一行</h5>${it ? `<div class="kv"><span>${it.no}</span><span>${it.name}</span></div>${aKv("库存", `${it.stock} ${it.unit}`)}${aKv("单价", aFmt(it.price) + " USD")}`
    : '<div class="muted">选中一行物品看库存和单价</div>'}</div>`;
}

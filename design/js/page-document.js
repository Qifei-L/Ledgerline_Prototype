// 单据页：销售发票（照 BC 43 Sales Invoice / 132 Posted Sales Invoice，精简）。表头分组 + 行（Jspreadsheet）+ 合计 + 信息栏
// 地址：page-document.html?no=SI-0114 · ?no=PSI-0108 · ?no=PSI-0108&edit=1 · ?new=1
const DIRECT = ["due", "promised", "dispute", "memo", "yourRef", "method", "payRef", "bank", "agent", "service", "tracking"];   // BC 1355 / 1409：已过账也能就地改
const DOC_PLACES = { USD: 2, KHR: 0, THB: 2 };
const DOC_LOCKED_UNTIL = "2026-10-31";   // 样张假设：10 月及以前已结账
const DOC_ST = { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"], unpaid: ["posted", "未收"], partial: ["warning", "部分收款"],
  paid: ["success", "已收清"], overdue: ["danger", "逾期"], cancelled: ["posted", "已取消"], corrected: ["posted", "已更正"] };
OPTIONS["物品"] = ITEMS.map(i => [i.no, i.name, i.unit]);
REVENUE_ACCOUNTS.forEach(a => { if (!OPTIONS["科目"].some(o => o[0] === a[0])) OPTIONS["科目"].push(a); });
const custCode = name => OPTIONS["客户"].find(o => o[1] === name)?.[0] || "";
const dm = (n, cur = dDoc.head.cur) => fmt(n, DOC_PLACES[cur] ?? 2);

// ---- 每张单据都有全部字段（样张没写的用默认值）；行补齐到 16 列 ----
const HEAD_DEFAULTS = { salesperson: "", dept: "", project: "", contact: "", vatDate: "", assignee: "", workDesc: "", inclVat: "", invDisc: "", vatRegNo: "",
  pmtDiscPct: "", pmtDiscDate: "", vatBusGroup: "国内", location: "主仓", billToCust: "", shipMethod: "" };
const normLine = r => r.length >= 16 ? r : r.length === 14 ? [...r.slice(0, 8), "", "", ...r.slice(8)] : [...r.slice(0, 8), "", "", "主仓", "", "", "", "", ""];
function normDoc(d) { d.head = { ...HEAD_DEFAULTS, vatDate: d.head.postDate, ...d.head }; d.lines = d.lines.map(normLine); return d; }
// ---- 打开哪张 ----
function loadDoc() {
  const q = new URLSearchParams(location.search), no = q.get("new") ? "SI-0120" : (q.get("no") || "SI-0120"), edit = q.get("edit") === "1";
  if (DOC_SAMPLES[no]) { const d = normDoc({ no, edit, ...JSON.parse(JSON.stringify(DOC_SAMPLES[no])) }), c = q.get("new") && OPTIONS["客户"].find(o => o[1] === q.get("cust"));
    if (c) { d.head.cust = c[1]; d.head.cur = c[2]; } return d; }   // 从客户“新建单据”来：带上客户
  const p = POSTED.find(i => i.no === no), i = p || DRAFTS.find(x => x.no === no);
  if (!i) return normDoc({ no: "SI-0120", edit: false, ...JSON.parse(JSON.stringify(DOC_SAMPLES["SI-0120"])) });
  const dead = i.st === "cancelled" || i.st === "corrected";
  return normDoc({ no, edit: edit && !dead, status: i.st, posted: !!p, dead, memoNo: i.memoNo, newNo: i.newNo, received: p && !dead ? i.gross - i.open : 0,
    head: { cust: i.cust, docDate: i.date, postDate: i.date, due: i.due, ext: i.ref || "", yourRef: "", memo: i.memo || "", terms: "30 天", method: "银行转账", cur: i.cur,
      rate: i.cur === "KHR" ? "4100" : i.cur === "THB" ? "35.30" : "", bank: i.cur === "KHR" ? "ACLEDA 瑞尔户" : i.cur === "THB" ? "Kasikorn 泰铢户" : "ABA 美元户",
      payRef: "", promised: "", dispute: "", shipTo: "", billTo: i.cust, shipDate: i.date, agent: "", service: "", tracking: "" },
    lines: [["科目", "6001", i.memo || "销售", 1, "项", i.amt, 0, i.rate ? "10%" : "0%"]] });
}
let dDoc = loadDoc(), dSnap = null, dWs = null, dSelY = -1, dBusy = false, dArmed = -1;
const canEdit = () => dDoc.posted ? dDoc.edit : dDoc.status === "open";

// ---- 表头：常规一直打开；付款、发货与开票默认收起，收起时一行摘要。每组先放常用的，其余在组底部“显示更多”里（BC 的标准 / 附加字段）----
// 字段：[键, 标签, 类型, 必填, 选项, 只在已过账显示, 在“显示更多”里]
const D_GROUPS = [
  { id: "gen", title: "常规", fixed: true, fields: [["cust", "客户", "cust", true], ["docDate", "单据日期", "date", true], ["postDate", "过账日期", "date", true], ["due", "到期日", "date"],
    ["ext", "外部单据编号", "text"], ["yourRef", "您的参考号", "text"], ["salesperson", "销售员", "select", false, ["", "Sokha Chan", "Dara Kim", "Lina Sok"]], ["memo", "备注（过账说明）", "text"],
    ["dept", "部门", "select", false, ["", "销售部", "工程部", "门店"]], ["project", "项目", "select", false, ["", "P-2026-018 金边 B 工地", "P-2026-021 暹粒酒店"]],
    ["contact", "联系人", "text", false, null, false, true], ["vatDate", "增值税日期", "date", false, null, false, true],
    ["assignee", "指派给", "select", false, ["", "Sokha Chan", "Dara Kim"], false, true], ["workDesc", "工作描述", "text", false, null, false, true]] },
  { id: "pay", title: "付款", fields: [["terms", "付款条件", "select", false, ["立即付款", "15 天", "30 天", "60 天"]], ["method", "付款方式", "select", false, ["银行转账", "现金", "支票"]],
    ["cur", "币种", "select", false, ["USD", "KHR", "THB"]], ["rate", "汇率", "rate"], ["inclVat", "价格含税", "switch"], ["invDisc", "整单折扣", "money"],
    ["vatRegNo", "客户税号", "text"], ["bank", "公司银行账户", "select", false, ["ABA 美元户", "ACLEDA 瑞尔户", "Kasikorn 泰铢户"]], ["payRef", "付款参考号", "text"],
    ["promised", "承诺付款日", "date", false, null, true], ["dispute", "争议状态", "select", false, ["", "有争议", "已解决"], true],
    ["pmtDiscPct", "付款折扣%", "num", false, null, false, true], ["pmtDiscDate", "付款折扣日期", "date", false, null, false, true],
    ["vatBusGroup", "增值税业务组", "select", false, ["国内", "出口（零税率）"], false, true]],
    sum: h => `${h.terms} · ${h.method} · ${h.cur}${h.cur !== "USD" && h.rate ? ` · 1 USD = ${h.rate} ${h.cur}` : ""}${h.inclVat ? " · 价格含税" : ""}${parseNum(h.invDisc) ? ` · 整单折扣 ${dm(parseNum(h.invDisc), h.cur)}` : ""}${h.promised ? ` · 承诺 ${h.promised.slice(5)} 付` : ""}` },
  { id: "ship", title: "发货与开票", fields: [["shipTo", "收货地址", "text"], ["location", "仓库 / 地点", "select", false, ["主仓", "金边二仓", "暹粒门店"]], ["billTo", "开票地址", "text"],
    ["agent", "承运商", "select", false, ["", "自提", "DHL", "Kerry"]], ["service", "承运服务", "text"], ["tracking", "包裹追踪号", "text"],
    ["billToCust", "开票客户", "billto", false, null, false, true], ["shipMethod", "发货方式", "select", false, ["", "送货上门", "自提", "快递"], false, true],
    ["shipDate", "发货日期", "date", false, null, false, true]],
    sum: h => `送到 ${h.shipTo || "—"} · ${h.location}${h.agent ? " · " + h.agent : " · 没有承运商"}${h.tracking ? " · " + h.tracking : ""}` },
];
const dOpen = { pay: false, ship: false }, dShowMore = { gen: false, pay: false, ship: false };
function dControl([k, label, type, req, opts]) {
  const v = dDoc.head[k] ?? "", ro = !canEdit(), miss = req && !v && !ro ? "missing" : "";
  if (type === "cust") return `<button class="field-btn ${miss}" id="fCust" ${ro ? "disabled" : ""}><span class="v ${v ? "" : "ph"}" id="fCustV">${v ? custCode(v) + " " + v : "选择客户…"}</span>${icon("updown")}</button>`;
  if (type === "select") return `<select class="input" data-k="${k}" ${ro ? "disabled" : ""}>${opts.map(o => `<option value="${o}" ${o === v ? "selected" : ""}>${o || "—"}</option>`).join("")}</select>`;
  if (type === "rate") return `<div class="affix wide"><input class="input num" data-k="rate" value="${v}" ${ro || dDoc.head.cur === "USD" ? "readonly" : ""} placeholder="${dDoc.head.cur === "USD" ? "本币，不用填" : ""}"><span class="sfx">${dDoc.head.cur === "USD" ? "" : dDoc.head.cur + " / USD"}</span></div>`;
  if (type === "switch") return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v ? "checked" : ""} ${ro ? "disabled" : ""}><span></span><em>${v ? "单价含税" : "单价不含税"}</em></label>`;
  if (type === "money") return `<div class="affix"><input class="input num" data-k="${k}" value="${v === "" ? "" : dm(parseNum(v) || 0)}" ${ro ? "readonly" : ""} placeholder="0"><span class="sfx">${dDoc.head.cur}</span></div>`;
  if (type === "num") return `<input class="input num" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} placeholder="0">`;
  if (type === "billto") return `<input class="input" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} placeholder="同客户（${dDoc.head.cust || "—"}）">`;
  return `<input class="input ${type === "date" ? "dt" : ""} ${miss}" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} autocomplete="off">`;
}
function renderHead() {
  $("dHead").innerHTML = D_GROUPS.map(g => {
    const open = g.fixed || dOpen[g.id], all = g.fields.filter(f => !f[5] || dDoc.posted), more = all.filter(f => f[6]), fields = all.filter(f => !f[6] || dShowMore[g.id]);
    return `<section class="ftab ${open ? "" : "closed"}" data-g="${g.id}"><div class="fh2" ${g.fixed ? "" : `data-gt="${g.id}" role="button" tabindex="0" aria-expanded="${open}"`}>${g.fixed ? "" : icon("down")}<span>${g.title}</span>${g.sum ? `<span class="fsum">${g.sum(dDoc.head)}</span>` : ""}</div>
      <div class="dform">${fields.map(f => `<div class="dfield"><label>${f[1]}${f[3] ? '<span class="req">*</span>' : ""}</label>${dControl(f)}</div>`).join("")}</div>
      ${more.length ? `<div class="dmore"><button class="btn more-t ${dShowMore[g.id] ? "open" : ""}" data-sm="${g.id}">${dShowMore[g.id] ? "显示更少" : `显示更多（${more.map(f => f[1]).join("、")}）`}</button></div>` : ""}</section>`;
  }).join("");
  if (canEdit()) $("dHead").querySelectorAll(".input.dt").forEach(el => jSuites.calendar(el, { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT,
    onchange: (e, v) => { const nv = String(v || "").slice(0, 10); if (nv === (dDoc.head[el.dataset.k] || "")) return; el.value = nv; setHead(el.dataset.k, nv); } }));
}
function addDays(d, n) { const t = new Date(d + "T00:00:00"); t.setDate(t.getDate() + n); return t.toISOString().slice(0, 10); }
function setHead(k, v) {
  dDoc.head[k] = v;
  if ((k === "docDate" || k === "terms") && dDoc.head.docDate) {   // 到期日跟着付款条件走
    const n = { "立即付款": 0, "15 天": 15, "30 天": 30, "60 天": 60 }[dDoc.head.terms] ?? 30; dDoc.head.due = addDays(dDoc.head.docDate, n);
  }
  if (k === "cur") dDoc.head.rate = v === "KHR" ? "4100" : v === "THB" ? "35.30" : "";
  if (k === "invDisc") dDoc.head.invDisc = v === "" ? "" : String(parseNum(v) ?? "");
  renderHead(); if (k === "inclVat" || k === "cur") buildLines(); else refresh();
}
$("dHead").addEventListener("change", e => { const el = e.target.closest("[data-k]"); if (el) setHead(el.dataset.k, el.type === "checkbox" ? (el.checked ? "1" : "") : el.value.trim()); });
$("dHead").addEventListener("click", e => {
  const t = e.target.closest("[data-gt]"); if (t) { dOpen[t.dataset.gt] = !dOpen[t.dataset.gt]; renderHead(); return; }
  const sm = e.target.closest("[data-sm]"); if (sm) { dShowMore[sm.dataset.sm] = !dShowMore[sm.dataset.sm]; renderHead(); return; }
  if (e.target.closest("#fCust")) openPicker($("fCust"), { valEl: $("fCustV"), tabs: ["客户"] });
});
$("dHead").addEventListener("keydown", e => { const t = e.target.closest("[data-gt]"); if (t && (e.key === "Enter" || e.key === " ")) { e.preventDefault(); t.click(); } });
// 选择器选完客户：picker.js 会改按钮上的字，这里跟着更新单据
new MutationObserver(() => { const v = $("fCustV"); if (!v || v.classList.contains("ph")) return; const name = v.textContent.replace(/^\S+\s/, ""); if (name !== dDoc.head.cust) setHead("cust", name); })
  .observe($("dHead"), { subtree: true, childList: true, characterData: true });

// ---- 行：和日记账同样的表格、键盘 ----
const L = { type: 0, no: 1, desc: 2, qty: 3, unit: 4, price: 5, disc: 6, vat: 7, amt: 8, gross: 9, loc: 10, dept: 11, proj: 12, itemRef: 13, deferral: 14, qtyInv: 15 };
const D_COLS = ["类型", "编号", "描述", "数量", "单位", "单价", "折扣%", "税", "金额", "含税金额", "仓库 / 地点", "部门", "项目", "物品参考号", "递延代码", "本次开票数量"];
let dHidden = new Set([L.loc, L.dept, L.proj, L.itemRef, L.deferral, L.qtyInv]);   // 默认隐藏，列设置里能打开
const ItemEditor = {
  createCell(cell, v) { cell.textContent = v ?? ""; },
  updateCell(cell, v) { cell.textContent = v ?? ""; },
  openEditor(cell, v, x, y, inst) {
    cell.classList.add("editor"); cell._val = undefined;
    cell.innerHTML = `<div class="ed-wrap"><input class="ed" readonly tabindex="-1">${icon("updown")}</div>`; cell.querySelector("input").value = v ?? "";
    openPicker(cell, { grid: { cell, inst }, tabs: ["物品", "科目"], tab: inst.getData()[y][L.type] === "科目" ? "科目" : "物品" });
  },
  closeEditor(cell, save, x, y, inst) { closePicker(); return save ? (cell._val !== undefined ? cell._val : inst.options.data[y][x]) : undefined; },
};
const lineUsed = r => !!r && [L.no, L.desc, L.qty, L.price].some(x => !blank(r[x]));
// 单价按“价格含税”开关：关 = 不含税，开 = 含税（金额 = 含税 ÷ (1 + 税率)）
const lineCalc = r => { const q = parseNum(r[L.qty]) || 0, p = parseNum(r[L.price]) || 0, d = parseNum(r[L.disc]) || 0, rate = parseFloat(r[L.vat]) / 100 || 0;
  const base = q * p, disc = base * d / 100, amt = base - disc, net = dDoc.head.inclVat ? amt / (1 + rate) : amt; return { base, disc, amt, net, vat: net * rate, gross: net * (1 + rate) }; };
// 整个单据：行合计，再按整单折扣（和单价同一口径）按比例摊到每行
function docTotals(rows) { const c = rows.map(lineCalc), sum = k => c.reduce((s, x) => s + x[k], 0), amt = sum("amt"), inv = Math.min(parseNum(dDoc.head.invDisc) || 0, amt), f = amt ? (amt - inv) / amt : 1;
  return { base: sum("base"), disc: sum("disc"), inv, net: sum("net") * f, vat: sum("vat") * f, gross: sum("gross") * f }; }
function lineProblems() {
  const out = [];
  [["cust", "客户"], ["docDate", "单据日期"], ["postDate", "过账日期"]].forEach(([k, n]) => { if (!dDoc.head[k]) out.push({ head: k, text: `${n}必填` }); });
  (dWs ? dWs.getData() : []).forEach((r, y) => { if (!lineUsed(r)) return;
    [[L.no, "编号"], [L.qty, "数量"], [L.price, "单价"]].forEach(([x, n]) => { if (blank(r[x])) out.push({ x, y, text: `第 ${y + 1} 行 · ${n}必填` }); }); });
  return canEdit() ? out : [];
}
function buildLines() {
  if (dWs) { try { jspreadsheet.destroy($("dLines")); } catch (_) {} $("dLines").innerHTML = ""; }
  const rows = dDoc.lines.map(r => [...r]); const blankRow = () => ["", "", "", "", "", "", "", "", "", "", "", "", "", "", "", ""];
  if (canEdit()) rows.push(blankRow(), blankRow());
  dWs = jspreadsheet($("dLines"), {
    worksheets: [{ data: rows, minDimensions: [16, rows.length], editable: canEdit(), tableOverflow: false, defaultColAlign: "left",
      allowInsertColumn: false, allowManualInsertColumn: false, allowDeleteColumn: false, allowRenameColumn: false, columnSorting: false, allowComments: false,
      columns: [{ title: "类型", type: "dropdown", source: ["物品", "科目"], width: 56 }, { title: "编号 *", type: ItemEditor, width: 84 }, { title: "描述", type: "text", width: 150 },
        { title: "数量 *", type: "numeric", width: 56, align: "right" }, { title: "单位", type: "text", width: 44 }, { title: dDoc.head.inclVat ? "单价（含税） *" : "单价 *", type: "numeric", width: 84, align: "right", mask: dDoc.head.cur === "KHR" ? "#,##0" : "#,##0.00", decimal: "." },
        { title: "折扣%", type: "numeric", width: 52, align: "right" }, { title: "税", type: "dropdown", source: ["10%", "0%"], width: 52 },
        { title: "金额", type: "text", readOnly: true, width: 92, align: "right" }, { title: "含税金额", type: "text", readOnly: true, width: 92, align: "right" },
        { title: "仓库 / 地点", type: "dropdown", source: ["主仓", "金边二仓", "暹粒门店"], width: 84 }, { title: "部门", type: "dropdown", source: ["销售部", "工程部", "门店"], width: 64 },
        { title: "项目", type: "dropdown", source: ["P-2026-018 金边 B 工地", "P-2026-021 暹粒酒店"], width: 120 }, { title: "物品参考号", type: "text", width: 84 },
        { title: "递延代码", type: "text", width: 64 }, { title: "本次开票数量", type: "numeric", width: 84, align: "right" }] }],
    toolbar: false,
    contextMenu: inst => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => inst.copy() }, { type: "line" }, { title: "撤销", shortcut: "Ctrl+Z", onclick: () => inst.undo() }, { title: "重做", shortcut: "Ctrl+Y", onclick: () => inst.redo() }],
    onchange: (inst, cell, x, y, v) => {   // 选了编号：带出类型、描述、单位、单价、税
      if (dBusy || +x !== L.no || blank(v)) return;
      const it = ITEMS.find(i => i.no === v), ac = REVENUE_ACCOUNTS.find(a => a[0] === v), r = inst.getData()[y]; dBusy = true;
      const set = (cx, val) => { if (blank(r[cx])) inst.setValueFromCoords(cx, y, val, true); };
      inst.setValueFromCoords(L.type, y, it ? "物品" : "科目", true); set(L.desc, it ? it.name : ac?.[1] || ""); set(L.unit, it ? it.unit : "项");
      if (it) set(L.price, it.price); set(L.qty, 1); set(L.vat, dDoc.head.cur === "THB" ? "0%" : "10%"); dBusy = false;
    },
    onafterchanges: () => setTimeout(refresh, 0), oneditionend: () => setTimeout(refresh, 0),
    oninsertrow: () => setTimeout(refresh, 0), ondeleterow: () => setTimeout(refresh, 0),
    onselection: (inst, x1, y1) => { dSelY = +y1; dFactbox(); },
  })[0];
  $("dLines").classList.toggle("list", !canEdit());   // 只读时行号上没有垃圾桶
  dHidden.forEach(x => dWs.hideColumn(x));
  refresh();
}
const dTd = (x, y) => dWs.records[y]?.[x]?.element;
function refresh() {
  if (!dWs) return;
  const data = dWs.getData(), probs = lineProblems(), cur = dDoc.head.cur;
  data.forEach((r, y) => {
    const tr = dTd(0, y)?.parentElement; if (!tr) return; const u = lineUsed(r), c = lineCalc(r);
    tr.classList.toggle("blank", !u);
    dTd(L.amt, y).textContent = u ? dm(c.net) : ""; dTd(L.gross, y).textContent = u ? dm(c.gross) : "";   // 行金额不含整单折扣（同 BC）
    [L.no, L.qty, L.price].forEach(x => dTd(x, y).classList.toggle("miss", probs.some(p => p.x === x && p.y === y)));
    tr.classList.toggle("err", probs.some(p => p.y === y));
  });
  const usedRows = data.filter(lineUsed), used = usedRows, T = docTotals(usedRows), incl = !!dDoc.head.inclVat;
  const got = dDoc.posted ? dDoc.received || 0 : 0, total = T.gross;
  const neg = v => v ? "(" + dm(v) + ")" : dm(0);
  $("dTotals").innerHTML = `<span>小计（${incl ? "含税" : "不含税"}）</span><span class="num">${dm(T.base)}</span><span>折扣</span><span class="num">${neg(T.disc)}</span>
    <span>整单折扣</span><span class="num">${neg(T.inv)}</span><span>${incl ? "其中税额" : "税额"}</span><span class="num">${dm(T.vat)}</span><span class="strong">含税合计</span><span class="num strong">${dm(total)} <span class="muted">${cur}</span></span>`
    + (dDoc.dead ? `<span>抵消</span><span class="num">${dDoc.memoNo || ""}</span><span class="strong">未收</span><span class="num strong">${dm(0)}</span>`
      : dDoc.posted ? `<span>已收</span><span class="num">${dm(got)}</span><span class="strong">未收</span><span class="num strong" style="${dDoc.status === "overdue" ? "color:var(--danger)" : ""}">${dm(Math.max(0, total - got))}</span>` : "");
  const shown = probs.slice(0, 3).map(p => `<button class="it" data-dj="${p.head || p.x + "," + p.y}">${p.text}</button>`).join('<span class="sep"> · </span>');
  $("dFoot").innerHTML = `<span><b>${used.length}</b> 行</span><span>含税合计<b>${dm(total)}</b> ${cur}</span><span class="grow"></span>`
    + (probs.length ? `<span class="issues"><span class="cnt">${icon("alert")}${probs.length} 个问题</span>${shown}${probs.length > 3 ? `<span class="sep"> · </span><span class="muted">还有 ${probs.length - 3} 条</span>` : ""}</span>`
      : canEdit() ? `<span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>` : "");
}
$("dFoot").addEventListener("click", e => {
  const b = e.target.closest("[data-dj]"); if (!b) return; const v = b.dataset.dj;
  if (v.includes(",")) { const [x, y] = v.split(",").map(Number); jspreadsheet.current = dWs; dWs.updateSelectionFromCoords(x, y, x, y); dTd(x, y).scrollIntoView({ block: "center" }); }
  else (v === "cust" ? $("fCust") : $("dHead").querySelector(`[data-k="${v}"]`))?.focus();
});
// 行的列设置：显示 / 隐藏（样子同列表页的列设置）
function dColMenu() {
  const locked = [L.type, L.no, L.qty, L.price, L.amt, L.gross], row = x => `<li data-x="${x}"><input type="checkbox" class="cbox" id="dc-${x}" ${dHidden.has(x) ? "" : "checked"} ${locked.includes(x) ? 'disabled title="这一列不能隐藏"' : ""}><label for="dc-${x}">${D_COLS[x]}</label>${locked.includes(x) ? icon("lock", "lock") : ""}</li>`;
  const all = D_COLS.map((_, x) => x);
  $("dColMenu").innerHTML = `<div class="cm-h">显示中</div><ul>${all.filter(x => !dHidden.has(x)).map(row).join("")}</ul><div class="cm-h">未显示</div><ul>${all.filter(x => dHidden.has(x)).map(row).join("") || '<div class="cm-none">没有</div>'}</ul>`
    + `<div class="cm-foot"><button data-dc="reset">恢复默认</button><span>已显示 ${all.length - dHidden.size} / ${all.length} 列</span></div>`;
}
$("dColBtn").addEventListener("click", e => { e.stopPropagation(); dColMenu(); $("dColMenu").hidden = !$("dColMenu").hidden; });
$("dColMenu").addEventListener("click", e => { e.stopPropagation(); if (e.target.closest("[data-dc='reset']")) { dHidden = new Set([L.loc, L.dept, L.proj, L.itemRef, L.deferral, L.qtyInv]); buildLines(); dFactbox(); dColMenu(); } });
$("dColMenu").addEventListener("change", e => { const cb = e.target.closest(".cbox"); if (!cb) return; const x = +cb.closest("li").dataset.x;
  cb.checked ? (dHidden.delete(x), dWs.showColumn(x)) : (dHidden.add(x), dWs.hideColumn(x)); dFactbox(); dColMenu(); });
// 行号左边 20px：垃圾桶，点两次删；最后一行按 Enter 加一行（同日记账）
$("dLines").addEventListener("mousedown", e => {
  const cell = e.target.closest("tbody td:first-child"); const disarmD = () => { if (dArmed >= 0) dTd(0, dArmed)?.parentElement.classList.remove("armed"); dArmed = -1; };
  if (!cell || !canEdit()) { disarmD(); return; }
  const tr = cell.parentElement, y = +tr.dataset.y, r = cell.getBoundingClientRect();
  if (e.clientX - r.left > 20 || tr.classList.contains("blank")) { disarmD(); return; }
  e.preventDefault(); e.stopPropagation();
  if (dArmed === y) { disarmD(); dWs.deleteRow(y, 1); return; }
  disarmD(); dArmed = y; tr.classList.add("armed");
}, true);
document.addEventListener("keydown", e => {
  if (e.key !== "Enter" || e.shiftKey || jspreadsheet.current !== dWs || !canEdit() || !$("pop").hidden) return;
  const last = dWs.getData().length - 1; if (dSelY !== last) return;
  setTimeout(() => { if (!lineUsed(dWs.getData()[last])) return; dWs.insertRow(1); dWs.updateSelectionFromCoords(L.no, last + 1, L.no, last + 1); }, 0);
}, true);

// ---- 信息栏：客户的情况 + 选中那一行的物品（同列表页的规则：打开单据就展开；放不下先收起左边页面栏） ----
const dFbKey = () => "ledgerline.factbox.销售发票单据";
function dFbStored() { try { return localStorage.getItem(dFbKey()); } catch (_) { return null; } }
function dFbFits() {
  const need = 36 + dWs.options.columns.reduce((s, c, x) => s + (dHidden.has(x) ? 0 : c.width || 0), 0);
  return need <= $("docFrame").querySelector(".pagebody").clientWidth - 280 - 12;
}
function dFactbox() {
  const m = dFbStored(), want = m ? m === "open" : true, side = $("subnavD"); $("dFbAuto").hidden = !m;
  if (want && !dFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; }
  if (side.dataset.auto && (!want || !dFbFits())) { side.classList.remove("closed"); delete side.dataset.auto; }   // 收起页面栏也放不下，就不收
  setFb($("fbD"), want && dFbFits());
  const c = dDoc.head.cust, mine = POSTED.filter(i => i.cust === c && i.open !== 0 && i.st !== "cancelled" && i.st !== "corrected");
  const sums = (list, k) => { const s = {}; list.forEach(i => s[i.cur] = (s[i.cur] || 0) + i[k]); return Object.entries(s).map(([cu, v]) => `<div class="kv"><span class="muted">未收</span><span class="num">${cu} <b>${fmt(v, DOC_PLACES[cu])}</b></span></div>`).join(""); };
  const r = dWs && dSelY >= 0 ? dWs.getData()[dSelY] : null, it = r && ITEMS.find(i => i.no === r[L.no]);
  $("fbDBody").innerHTML = (c ? `<div class="fs"><h5>客户 · ${c}</h5>${sums(mine, "open") || '<div class="muted">没有未收</div>'}
      ${mine.some(i => i.st === "overdue") ? `<div class="kv"><span class="muted">其中逾期</span><span class="num" style="color:var(--danger)">${fmt(mine.filter(i => i.st === "overdue").reduce((s, i) => s + i.open, 0), DOC_PLACES[mine[0].cur])}</span></div>` : ""}</div>
    <div class="fs"><h5>未收的发票</h5>${mine.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${mine.map(i => `<tr><td><a class="lk" href="page-document.html?no=${i.no}">${i.no}</a></td><td>${i.due.slice(5)}</td><td class="num">${fmt(i.open, DOC_PLACES[i.cur])}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>`
    : `<div class="fs muted">选好客户后显示他的余额和未收的发票</div>`)
    + `<div class="fs"><h5>这一行的物品</h5>${it ? `<div class="kv"><span>${it.no}</span><span>${it.name}</span></div><div class="kv"><span class="muted">库存</span><span class="num">${it.stock} ${it.unit}</span></div><div class="kv"><span class="muted">单价</span><span class="num">${fmt(it.price)} USD</span></div>`
      : `<div class="muted">${r && lineUsed(r) ? "这一行不是物品" : "选中一行物品看库存和单价"}</div>`}</div>`;
}
$("fbD").querySelector("[data-fbtoggle]").addEventListener("click", () => {
  const side = $("subnavD");
  if (!$("fbD").classList.contains("closed") && !dFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; }
  if (!dFbFits()) { setFb($("fbD"), false); toast("显示的列太多，放不下信息栏", true); return; }
  try { localStorage.setItem(dFbKey(), $("fbD").classList.contains("closed") ? "closed" : "open"); } catch (_) {} $("dFbAuto").hidden = false;
});
$("dFbAuto").onclick = () => { try { localStorage.removeItem(dFbKey()); } catch (_) {} dFactbox(); };
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => { const sn = b.closest(".subnav"); sn.classList.toggle("closed"); delete sn.dataset.auto; dFactbox(); });
addEventListener("resize", () => dWs && dFactbox());

// ---- 页头：面包屑、标题 + 状态点、按状态给操作 ----
const dMore = items => `<span class="dd"><button class="btn outline icon" data-dmore aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${items.map(([a, t, red]) => `<button data-da="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
function renderTop() {
  const [cls, label] = DOC_ST[dDoc.status] || ["posted", dDoc.status];
  $("dCrumbs").innerHTML = `<a href="page-list.html">销售发票</a>${icon("right")}<span class="here">${dDoc.no}</span>`;
  $("dTitle").innerHTML = `${dDoc.no}<small>${dDoc.posted ? "已过账销售发票" : "销售发票"}</small>`;
  $("dBadge").className = "badge " + cls; $("dBadge").textContent = label;
  $("dNote").innerHTML = dDoc.dead ? (dDoc.status === "corrected" ? `已更正为 <a class="lk" href="page-document.html?no=${dDoc.newNo}">${dDoc.newNo}</a>` : `已取消（${dDoc.memoNo} 抵消）`) : dDoc.edit ? "修改中：到期日、付款方式、备注等直接保存；改了别的，保存后生成新发票" : dDoc.status === "released" ? "已发布，要改先取消发布" : dDoc.status === "pending" ? "等审批，审批完才能改" : "";
  let acts;
  if (dDoc.dead) acts = `<button class="btn outline" data-da="print">${icon("printer")}打印</button>` + dMore([["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"]]);
  else if (dDoc.posted && dDoc.edit) acts = `<button class="btn outline" data-da="cancel">取消</button><button class="btn" data-da="save">保存</button>`;
  else if (dDoc.posted) acts = `<button class="btn outline" data-da="edit">修改</button><button class="btn outline" data-da="print">${icon("printer")}打印</button><button class="btn" data-da="receive">收款</button>`
    + dMore([["delete", "删除", true], ["credit", "开贷项通知单"], ["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"], ["email", "发邮件"]]);
  else acts = `<button class="btn outline" data-da="preview">预览过账</button>` + (dDoc.status === "released" ? `<button class="btn outline" data-da="reopen">取消发布</button>` : dDoc.status === "open" ? `<button class="btn outline" data-da="release">发布</button>` : "")
    + `<button class="btn outline" data-da="print">${icon("printer")}打印</button><button class="btn" data-da="post">${icon("check")}过账</button>`
    + dMore([["copy", "复制"], ["delete", "删除", true], ["approve", "发送审批"], ["email", "发邮件"]]);
  $("dActs").innerHTML = acts; paintIcons($("dActs"));
}
function renderAll() { renderTop(); renderHead(); buildLines(); dFactbox(); }
$("dActs").addEventListener("click", e => { const b = e.target.closest("[data-dmore]"); if (!b) return; e.stopPropagation(); const m = b.nextElementSibling; m.hidden = !m.hidden; });

// ---- 对话框：一行确认 / 一句话提示 / 过账预览 ----
function dDialog(html, buttons) {
  const ov = $("docDlg");
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:${html.includes("<table") ? 520 : 380}px">${html}<div class="foot">${buttons.map(([k, t, cls]) => `<button class="btn ${cls || "outline"}" data-dlg="${k}">${t}</button>`).join("")}</div></div>`;
  ov.hidden = false;
  return new Promise(res => { ov.onclick = ev => { const b = ev.target.closest("[data-dlg]"); if (b || ev.target === ov) { ov.hidden = true; res(b ? b.dataset.dlg : "cancel"); } }; });
}
const dBlock = verb => dDoc.received > 0 ? [`这张发票已收款，先撤销收款再${verb}`, "unapply", "撤销收款"]
  : dDoc.head.postDate <= DOC_LOCKED_UNTIL ? ["这个月已结账，请开贷项通知单调整", "credit", "开贷项通知单"] : null;
async function dNotice([line, act, label]) {
  const r = await dDialog(`<p class="notice-line">${icon("alert")}<span><b>${dDoc.no}</b>：${line}</span></p>`, [["cancel", "知道了", "ghost"], [act, label]]);
  if (r !== "cancel") toast(`${label}（样张不做事）`);
}
const currentLines = () => dWs.getData().filter(lineUsed).map(r => r.map((v, x) => x === L.amt || x === L.gross || v === "" || v == null ? "" : String(v)));
$("dActs").addEventListener("click", async e => {
  const b = e.target.closest("[data-da]"); if (!b) return; const a = b.dataset.da; b.closest(".menu")?.setAttribute("hidden", "");
  if (a === "post") { const n = lineProblems().length; if (n) { toast(`还有 ${n} 个问题，改好再过账`, true); return; } toast(`已过账为 PSI-0121（样张不改数据）`); return; }
  if (a === "release" || a === "reopen") { dDoc.status = a === "release" ? "released" : "open"; renderAll(); toast(a === "release" ? "已发布" : "已取消发布"); return; }
  if (a === "preview") {
    const T = docTotals(dWs.getData().filter(lineUsed)), net = T.net, vat = T.vat;
    const r = await dDialog(`<div><h4>预览过账 · ${dDoc.no}</h4><div class="desc">过账后会生成下面的分录（${dDoc.head.cur}）</div></div>
      <div class="tablebox"><table class="tbl"><thead><tr><th>科目</th><th class="num">借方</th><th class="num">贷方</th></tr></thead><tbody>
      <tr><td>1122 应收账款 · ${dDoc.head.cust || "（客户）"}</td><td class="num">${dm(net + vat)}</td><td></td></tr>
      <tr><td>6001 主营业务收入</td><td></td><td class="num">${dm(net)}</td></tr>${vat ? `<tr><td>2221 应交税费 · 增值税</td><td></td><td class="num">${dm(vat)}</td></tr>` : ""}</tbody></table></div>`,
      [["cancel", "关闭"], ["post", "过账"]]);
    if (r === "post") $("dActs").querySelector('[data-da="post"]').click(); return;
  }
  if (a === "delete") {
    if (dDoc.posted) { const bl = dBlock("删"); if (bl) { dNotice(bl); return; } }
    const r = await dDialog(`<div><h4>删除 ${dDoc.no}？</h4></div>`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
    if (r === "ok") { toast(""); $("toastText").innerHTML = `已删除 · <a class="lk" href="page-list.html">回到列表</a>`; } return;
  }
  if (a === "edit") { dDoc.edit = true; dSnap = JSON.stringify({ head: dDoc.head, lines: currentLines() }); renderAll(); return; }
  if (a === "cancel") { const s = JSON.parse(dSnap); Object.assign(dDoc, { head: s.head, lines: s.lines, edit: false }); renderAll(); return; }
  if (a === "save") {
    const s = JSON.parse(dSnap), changed = Object.keys(dDoc.head).filter(k => (dDoc.head[k] ?? "") !== (s.head[k] ?? "")), linesChanged = JSON.stringify(currentLines()) !== JSON.stringify(s.lines);
    if (!changed.length && !linesChanged) { dDoc.edit = false; renderAll(); toast("没有改动"); return; }
    if (!linesChanged && changed.every(k => DIRECT.includes(k))) { dDoc.lines = currentLines(); dDoc.edit = false; renderAll(); toast("已保存"); return; }
    const bl = dBlock("改"); if (bl) { dNotice(bl); return; }
    dDoc.lines = currentLines(); Object.assign(dDoc, { no: "PSI-0121", edit: false, received: 0, status: dDoc.head.due < TODAY ? "overdue" : "unpaid" });
    renderAll(); toast(""); $("toastText").innerHTML = `已保存为 <a class="lk" href="#">PSI-0121</a>`; return;
  }
  toast(`${b.textContent.trim()}（样张不做事）`);
});

renderAll();
if (dDoc.edit) dSnap = JSON.stringify({ head: dDoc.head, lines: currentLines() });   // ?edit=1 直接进修改
paintIcons();

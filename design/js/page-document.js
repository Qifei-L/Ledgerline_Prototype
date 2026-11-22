// 单据页引擎：销售的全部单据共用这一份代码，按单据类型（编号前缀）挑 js/doc-types.js 的配置。
// 表头分组 + 行（Jspreadsheet）+ 合计 + 信息栏 + 按状态的动作。
// 地址：?no=SI-0114 · ?no=PSI-0108&edit=1 · ?no=SO-0051 · ?doc=cm&no=SCM-002 · ?new=1（发票）· ?new=order · ?doc=cm&new=1&from=PSI-0108（开贷项通知单）
const Q = new URLSearchParams(location.search);
const DOC_PLACES = { USD: 2, KHR: 0, THB: 2 };
const DOC_LOCKED_UNTIL = "2026-10-31";   // 样张假设：10 月及以前已结账
// 新建时的下一个编号；过账 / 生成后的编号（样张不改数据，只在提示里用）
const NEXT_NO = { invoice: "SI-0121", quote: "SQ-0047", order: "SO-0058", blanket: "BSO-0006", cm: "SCR-0007", ro: "SRO-0005", rm: "RM-0005", fc: "FCM-0003" };
const NEXT_POSTED = { invoice: "PSI-0121", order: "PSI-0122", shipment: "PSS-0036", cm: "SCM-004", rr: "PRR-0003", rm: "IRM-0003", fc: "IFCM-0002", cancelInv: "PSI-0122" };
const DOC_DEFAULT = { invoice: "SI-0120", quote: "SQ-0041", order: "SO-0051", blanket: "BSO-0003", shipment: "PSS-0033", cm: "SCR-0004", ro: "SRO-0002", rr: "PRR-0002", rm: "RM-0003", fc: "FCM-0002" };
OPTIONS["物品"] = ITEMS.filter(i => i.blocked !== "是").map(i => [i.no, i.name, i.unit]);
REVENUE_ACCOUNTS.forEach(a => { if (!OPTIONS["科目"].some(o => o[0] === a[0])) OPTIONS["科目"].push(a); });
const custCode = name => OPTIONS["客户"].find(o => o[1] === name)?.[0] || "";
const clone = o => JSON.parse(JSON.stringify(o));
const rateStr = cur => cur === "KHR" ? "4100" : cur === "THB" ? "35.30" : "";
const bankOf = cur => cur === "KHR" ? "ACLEDA 瑞尔户" : cur === "THB" ? "Kasikorn 泰铢户" : "ABA 美元户";
const docRate = h => h.cur === "USD" ? 1 : parseNum(h.rate) || RATE[h.cur] || 1;
const addDays = (d, n) => { const t = new Date(d + "T00:00:00"); t.setDate(t.getDate() + n); return t.toISOString().slice(0, 10); };
const TERMS_DAYS = { "立即付款": 0, "15 天": 15, "30 天": 30, "60 天": 60 };
const vatOf = rate => rate ? "10%" : "0%";

// ================= 打开哪张 =================
const KIND = docKindFromUrl(), T = DOC_TYPES[KIND];
// 客户带出来的表头字段（BC：选客户时从客户卡片带出）
function custHead(name) {
  const o = OPTIONS["客户"].find(c => c[1] === name), no = o?.[0] || "", m = CUST_MASTER[no] || {}, cur = (o && o[2]) || "USD";
  return { cust: name || "", custNo: no, contact: m.contact || "", address: m.address || "", address2: "", city: m.city || "", postCode: m.postCode || "", phone: m.phone || "", mobile: m.mobile || "",
    email: m.email || "", vatRegNo: m.vatRegNo || "", terms: m.terms || "30 天", method: m.method || "银行转账", salesperson: m.salesperson || "", location: m.location || "金边仓",
    vatBusGroup: m.vatBus === "出口" ? "出口（零税率）" : "国内", finTerms: m.finCharge || "", cur, rate: rateStr(cur), bank: bankOf(cur), custPg: typeof custPg === "function" ? custPg(name) : "国内" };
}
function blankHead(cust) {
  const h = { ...custHead(cust), docDate: TODAY, postDate: TODAY, orderDate: TODAY, vatDate: TODAY, shipDate: TODAY, due: addDays(TODAY, 30), validTo: addDays(TODAY, 30),
    inclVat: "", invDisc: "", ext: "", yourRef: "", memo: "", dept: "", project: "", shipToOpt: "默认（销售客户地址）", billToOpt: "默认（客户）", shipTo: "", billTo: "", agent: "", service: "", tracking: "",
    appliesType: "", appliesNo: "", level: 1, terms: KIND === "rm" ? "标准" : undefined, shipAdvice: "部分", prepPct: "", prepTerms: "", prepDue: "" };
  if (KIND !== "rm") h.terms = custHead(cust).terms;
  if (KIND === "cm") h.due = TODAY;
  if (KIND === "rm" || KIND === "fc") h.due = addDays(TODAY, KIND === "rm" ? 7 : 14);
  return h;
}
// 行：数组样张 → 对象（键 = 配置的 arrayKeys）
const toObjLines = lines => (lines || []).map(r => {
  if (!Array.isArray(r)) return { ...r };
  const o = {}; T.lines.arrayKeys.forEach((k, i) => o[k] = r[i] ?? "");
  if (KIND === "invoice" && r.length <= 8) o.loc = "金边仓";
  return o;
});
const glLine = (desc, amt, rate, loc, extra = {}) => ({ type: "科目", no: "6001", desc, loc: loc || "金边仓", qty: 1, unit: "项", price: amt, disc: 0, vat: vatOf(rate), ...extra });
const ileLines = (no, f) => ILE.filter(e => e.docNo === no).map(e => { const it = itemByNo(e.item); return { type: "物品", no: e.item, desc: e.desc, loc: e.loc, unit: it?.unit || "", ...f(e) }; });
// 清单行 → 单据（样张没有完整表头和行的单据，从清单的数据拼出来）
function fromRow(no) {
  const h0 = r => ({ ...blankHead(r.cust), cur: r.cur, rate: rateStr(r.cur), bank: bankOf(r.cur) });
  let r;
  if (KIND === "invoice") {
    const p = POSTED.find(i => i.no === no); r = p || DRAFTS.find(x => x.no === no);
    const e = !r && CLE.find(x => x.no === no && x.type === "发票");   // 更早的发票（只在客户分类账里，已收清）
    if (e) return { status: e.rem ? "unpaid" : "paid", posted: true, received: e.orig - e.rem, head: { ...h0(e), docDate: e.date, postDate: e.date, vatDate: e.date, due: e.due, memo: e.memo || "", shipDate: e.date, billTo: e.cust },
      lines: [glLine(e.memo || "销售", e.cur === "KHR" ? Math.round(e.orig / 1.1) : Math.round(e.orig / 1.1 * 100) / 100, 0.1)] };
    if (!r) return null;
    const dead = r.st === "cancelled" || r.st === "corrected";
    return { status: r.st, posted: !!p, dead, memoNo: r.memoNo, newNo: r.newNo, received: p && !dead ? r.gross - r.open : 0,
      head: { ...h0(r), docDate: r.date, postDate: r.date, vatDate: r.date, due: r.due, ext: r.ref || "", memo: r.memo || "", shipDate: r.date, billTo: r.cust },
      lines: [glLine(r.memo || "销售", r.amt, r.rate)] };
  }
  if (KIND === "quote" && (r = QUOTES.find(x => x.no === no))) return { status: r.st, head: { ...h0(r), docDate: r.docDate, validTo: r.validTo, accepted: r.accepted ? "1" : "", acceptedDate: r.acceptedDate,
    due: r.due, reqDel: r.reqDel, ext: r.ref, contact: r.contact || custHead(r.cust).contact, location: r.location, assignee: r.assignee, salesperson: r.salesperson, workDesc: r.memo }, lines: [glLine(r.memo, r.amt, r.rate, r.location)] };
  if (KIND === "order" && (r = ORDERS.find(x => x.no === no))) { const sh = r.complete ? 1 : 0;
    return { status: r.st, head: { ...h0(r), docDate: r.docDate, postDate: r.postDate, orderDate: r.docDate, due: r.due, shipDate: r.shipDate, ext: r.ref, location: r.location, assignee: r.assignee, quoteNo: r.quoteNo, workDesc: r.memo },
      lines: [glLine(r.memo, r.amt, r.rate, r.location, { toShip: 1 - sh, shipped: sh, toInv: 1, invoiced: 0, shipDate: r.shipDate, blanketNo: r.blanketNo })] }; }
  if (KIND === "blanket" && (r = BLANKETS.find(x => x.no === no))) return { status: r.st, head: { ...h0(r), docDate: r.docDate, orderDate: r.docDate, ext: r.ref, contact: r.contact, location: r.location,
    assignee: r.assignee, salesperson: r.salesperson, archived: 0 }, lines: [glLine(r.memo, r.amt, r.rate, r.location, { toShip: 0, shipped: 0, invoiced: 0, shipDate: "" })] };
  if (KIND === "shipment" && (r = SHIPMENTS.find(x => x.no === no))) return { status: r.st, posted: true, head: { ...h0(r), postDate: r.date, docDate: r.date, orderNo: r.orderNo, ext: r.ref, location: r.location,
    shipDate: r.shipDate, agent: r.agent, tracking: r.tracking, printed: r.printed, billTo: r.cust, shipTo: custHead(r.cust).address },
    lines: ileLines(no, e => ({ qty: -e.qty, invoiced: r.st === "invoiced" ? -e.qty : 0, shipDate: r.shipDate, correction: e.qty > 0 })) };
  if (KIND === "cm") {
    const p = CM_POSTED.find(x => x.no === no); r = p || CM_DRAFTS.find(x => x.no === no); if (!r) return null;
    return { status: r.st, posted: !!p, corrective: !!r.corrective, rem: r.rem, gross: r.gross, newNo: r.newNo,
      head: { ...h0(r), postDate: r.date, docDate: r.date, due: r.due, appliesType: r.applies ? "发票" : "", appliesNo: r.applies || "", memo: r.memo, ext: r.ref || "", contact: r.contact || custHead(r.cust).contact,
        assignee: r.assignee || "", location: r.loc, preAssigned: r.src || "", printed: r.printed ?? "", correctiveTxt: p ? (r.corrective ? "是" : "否") : "", cancelledTxt: p ? (r.st === "cancelled" ? "是" : "否") : "" },
      lines: [glLine(r.memo, r.amt, r.rate, r.loc)] };
  }
  if (KIND === "ro" && (r = RO_DRAFTS.find(x => x.no === no))) { const rc = r.received ? 1 : 0;
    return { status: r.st, head: { ...h0(r), docDate: r.date, orderDate: r.date, ext: r.ref, appliesType: r.applies ? "发票" : "", appliesNo: r.applies, memo: r.memo, assignee: r.assignee, location: r.loc },
      lines: [glLine(r.memo, r.amt, r.rate, r.loc, { reason: "", toRcv: 1 - rc, received: rc, toInv: 1, invoiced: 0 })] }; }
  if (KIND === "rr" && (r = RR_POSTED.find(x => x.no === no))) return { status: r.st, posted: true, head: { ...h0(r), postDate: r.date, docDate: r.date, returnOrder: r.order, printed: r.printed, billToCust: custCode(r.cust), billTo: r.cust, shipDate: r.date },
    memoNo: r.memoNo, lines: ileLines(no, e => ({ qty: e.qty, reason: "质量", invoiced: r.memoNo ? e.qty : 0, rcvNotInv: r.memoNo ? 0 : e.qty, shipDate: r.date })) };
  if (KIND === "rm" || KIND === "fc") {
    const issued = KIND === "rm" ? RM_ISSUED : FC_ISSUED, p = issued.find(x => x.no === no); r = p || (KIND === "rm" ? RM_DRAFTS : FC_DRAFTS).find(x => x.no === no); if (!r) return null;
    const invs = POSTED.filter(i => i.cust === r.cust && i.open > 0 && i.due < r.date);
    const text = (desc, lt) => ({ type: "", no: "", docType: "", docNo: "", due: "", desc, origAmt: "", remAmt: "", amt: "", lineType: lt, level: "" });
    const lines = [text(`截至 ${r.date}，以下款项已逾期，请尽快付款。`, "开头文本"),
      ...invs.map(i => ({ type: "客户分类账分录", no: "", docType: "发票", docNo: i.no, due: i.due, desc: i.memo, origAmt: i.gross, remAmt: i.open, amt: KIND === "fc" ? r.interest : 0, lineType: KIND === "rm" ? "催款单行" : "", level: r.level || "" }))];
    if (KIND === "rm" && r.fee) lines.push({ type: "科目", no: "6051", docType: "", docNo: "", due: "", desc: r.level > 1 ? `第 ${r.level} 次催款附加费` : "催款附加费", origAmt: "", remAmt: "", amt: r.fee, lineType: "附加费", level: "" });
    if (KIND === "rm") lines.push(text("如已付款，请忽略本催款单。", "结尾文本"));
    return { status: p ? r.st : "open", posted: !!p, head: { ...h0(r), postDate: r.date, docDate: r.date, due: r.due, level: r.level || "", terms: r.terms, finTerms: KIND === "fc" ? r.terms : custHead(r.cust).finTerms,
      assignee: r.assignee || "", preAssigned: r.src || "", printed: r.printed ?? "", canceledTxt: p ? (r.st === "canceled" ? "是" : "否") : "" }, lines };
  }
  return null;
}
// 从别的单据复制行（开贷项通知单、复制成发票、开销售退货单）：同名的键照搬
function copyFrom(srcNo) {
  const k = docKindOf(srcNo), s = k && sampleOf(k, srcNo); if (!s) return null;
  const lines = s.lines.filter(l => l.type).map(l => ({ type: l.type, no: l.no, desc: l.desc, loc: l.loc || s.head.location, qty: l.qty, unit: l.unit, price: l.price ?? (itemByNo(l.no)?.price || 0) * docRate(s.head),
    disc: l.disc || 0, vat: l.vat || "10%", dept: l.dept || "", proj: l.proj || "", applFrom: l.type === "物品" ? `${srcNo} 的物品分录` : "" }));
  return { head: s.head, lines };
}
function sampleOf(kind, no) {   // 不管当前页面是什么类型，按编号拿一张单据（只用来复制）
  const t = DOC_TYPES[kind]; if (!t) return null;
  const smp = { ...DOC_SAMPLES, ...DOC_SAMPLES_A, ...DOC_SAMPLES_B }[no];
  if (smp) return { head: smp.head, lines: (smp.lines || []).map(r => Array.isArray(r) ? Object.fromEntries((t.lines.arrayKeys || []).map((k, i) => [k, r[i] ?? ""])) : r) };
  if (kind === "invoice") { const p = POSTED.find(i => i.no === no); if (p) return { head: { ...custHead(p.cust), cur: p.cur, rate: rateStr(p.cur) }, lines: [glLine(p.memo, p.amt, p.rate)] }; }
  if (kind === "cm") { const p = CM_POSTED.find(i => i.no === no); if (p) return { head: { ...custHead(p.cust), cur: p.cur, rate: rateStr(p.cur) }, lines: [glLine(p.memo, p.amt, p.rate)] }; }
  return null;
}
function loadDoc() {
  const isNew = !!Q.get("new"), edit = Q.get("edit") === "1";
  if (isNew) {
    const d = { no: NEXT_NO[KIND] || DOC_DEFAULT[KIND], status: "open", isNew: true, head: blankHead(Q.get("cust") || ""), lines: [] };
    const from = Q.get("from") || Q.get("fromcm") || Q.get("fromship");
    if (from) { const c = copyFrom(from);
      if (c) { Object.assign(d.head, custHead(c.head.cust), { cur: c.head.cur, rate: c.head.rate || rateStr(c.head.cur), bank: bankOf(c.head.cur), inclVat: c.head.inclVat || "", dept: c.head.dept || "", project: c.head.project || "" });
        d.lines = c.lines;
        if (KIND === "cm") { Object.assign(d.head, { appliesType: "发票", appliesNo: from }); d.fromNote = `从 ${from} 复制，过账后冲 ${from} 的未收。`; }
        else if (KIND === "ro") { d.lines.forEach(l => Object.assign(l, { reason: "", toRcv: l.qty, received: 0, toInv: l.qty, invoiced: 0 })); d.fromNote = `从 ${from} 复制行，收货后按原发货成本入库。`; }
        else d.fromNote = `从 ${from} 复制行。`; } }
    return d;
  }
  let no = Q.get("no") || DOC_DEFAULT[KIND], miss = false;
  const smp = (KIND === "invoice" ? DOC_SAMPLES : { ...DOC_SAMPLES_A, ...DOC_SAMPLES_B })[no];
  let d = smp ? { ...clone(smp) } : fromRow(no);
  if (!d && !docIsPosted(no) && NEXT_NO[KIND]) d = { status: "open", head: blankHead(Q.get("cust") || ""), lines: [], unknown: true };   // 刚生成的（样张里没有内容）
  if (!d) { miss = no; no = DOC_DEFAULT[KIND]; const fb = { ...DOC_SAMPLES, ...DOC_SAMPLES_A, ...DOC_SAMPLES_B }[no]; d = fb ? clone(fb) : fromRow(no); }
  d.no = no; d.head = { ...blankHead(d.head.cust), ...d.head }; d.lines = toObjLines(d.lines);
  if (d.head.canceled === true) d.head.canceledTxt = "是";
  if (KIND === "cm" && d.posted) { const p = CM_POSTED.find(x => x.no === no); if (p) Object.assign(d, { corrective: p.corrective, rem: p.rem, gross: p.gross }); d.head.correctiveTxt = d.corrective ? "是" : "否"; d.head.cancelledTxt = d.status === "cancelled" ? "是" : "否"; }
  if (KIND === "rr") d.memoNo = d.memoNo || RR_POSTED.find(x => x.no === no)?.memoNo || "";
  d.posted = !!(d.posted || T.posted); d.dead = d.dead || (KIND === "invoice" && (d.status === "cancelled" || d.status === "corrected"));
  d.edit = edit && d.posted && !d.dead && d.status !== "undone" && d.status !== "cancelled" && d.status !== "canceled";
  d.missing = miss;
  return d;
}
let dDoc = loadDoc(), dSnap = null, dWs = null, dSelY = -1, dBusy = false, dArmed = -1;
const dm = (n, cur = dDoc.head.cur) => fmt(n, DOC_PLACES[cur] ?? 2);
const COLS = T.lines.cols, CX = Object.fromEntries(COLS.map((c, x) => [c.k, x]));
const isAmountDoc = T.totals === "amount" || Array.isArray(T.totals);
// 能不能改：未过账 = 未发布时能改（已发布只有 editableWhenReleased 的列）；已过账 = “修改”时只有 direct 的字段（发票是方案 B，全部能改）
const headEditable = k => dDoc.posted ? dDoc.edit && (!!T.invoice || (T.direct || []).includes(k)) : dDoc.status === "open";
const rowsAddable = () => !T.lines.readOnly && (dDoc.posted ? dDoc.edit && !!T.invoice : dDoc.status === "open");
const colEditable = c => !c.ro && !c.calc && !T.lines.readOnly && (dDoc.posted ? dDoc.edit && !!T.invoice : dDoc.status === "open" || (dDoc.status === "released" && (T.editableWhenReleased || []).includes(c.k)));
const anyEditable = () => (dDoc.posted && dDoc.edit) || dDoc.status === "open" || COLS.some(colEditable);

// ================= 表头 =================
const dOpen = {}, dShowMore = {};
function dControl([k, label, type, req, opts]) {
  const v = dDoc.head[k] ?? "", ro = !headEditable(k) || type === "ro", miss = req && !v && !ro ? "missing" : "";
  if (type === "cust") return `<button class="field-btn ${miss}" id="fCust" ${ro ? "disabled" : ""}><span class="v ${v ? "" : "ph"}" id="fCustV">${v ? custCode(v) + " " + v : "选择客户…"}</span>${icon("updown")}</button>`;
  if (type === "select") return `<select class="input" data-k="${k}" ${ro ? "disabled" : ""}>${[...new Set([...(opts || []), v])].map(o => `<option value="${o}" ${o === v ? "selected" : ""}>${o || "—"}</option>`).join("")}</select>`;
  if (type === "rate") return `<div class="affix wide"><input class="input num" data-k="rate" value="${v}" ${ro || dDoc.head.cur === "USD" ? "readonly" : ""} placeholder="${dDoc.head.cur === "USD" ? "本币，不用填" : ""}"><span class="sfx">${dDoc.head.cur === "USD" ? "" : dDoc.head.cur + " / USD"}</span></div>`;
  if (type === "switch") return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v ? "checked" : ""} ${ro ? "disabled" : ""}><span></span><em>${v ? "单价含税" : "单价不含税"}</em></label>`;
  if (type === "check") return `<label class="tgl"><input type="checkbox" data-k="${k}" ${v ? "checked" : ""} ${ro ? "disabled" : ""}><span></span><em>${v ? "是" : "否"}</em></label>`;
  if (type === "money") return `<div class="affix"><input class="input num" data-k="${k}" value="${v === "" ? "" : dm(parseNum(v) || 0)}" ${ro ? "readonly" : ""} placeholder="0"><span class="sfx">${dDoc.head.cur}</span></div>`;
  if (type === "num") return `<input class="input num" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} placeholder="0">`;
  if (type === "billto") return `<input class="input" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} placeholder="同客户（${dDoc.head.cust || "—"}）">`;
  return `<input class="input ${type === "date" && !ro ? "dt" : ""} ${miss}" data-k="${k}" value="${v}" ${ro ? "readonly" : ""} autocomplete="off">`;
}
function renderHead() {
  $("dHead").innerHTML = T.groups.map(g => {
    const open = g.fixed || dOpen[g.id], all = g.fields.filter(f => !f[5] || dDoc.posted), more = all.filter(f => f[6]), fields = all.filter(f => !f[6] || dShowMore[g.id]);
    return `<section class="ftab ${open ? "" : "closed"}" data-g="${g.id}"><div class="fh2" ${g.fixed ? "" : `data-gt="${g.id}" role="button" tabindex="0" aria-expanded="${!!open}"`}>${g.fixed ? "" : icon("down")}<span>${g.title}</span>${g.sum ? `<span class="fsum">${g.sum(dDoc.head)}</span>` : ""}</div>
      <div class="dform">${fields.map(f => `<div class="dfield"><label>${f[1]}${f[3] && f[2] !== "ro" ? '<span class="req">*</span>' : ""}</label>${dControl(f)}</div>`).join("")}</div>
      ${more.length ? `<div class="dmore"><button class="btn more-t ${dShowMore[g.id] ? "open" : ""}" data-sm="${g.id}">${dShowMore[g.id] ? "显示更少" : `显示更多（${more.map(f => f[1]).join("、")}）`}</button></div>` : ""}</section>`;
  }).join("");
  $("dHead").querySelectorAll(".input.dt").forEach(el => jSuites.calendar(el, { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT,
    onchange: (e, v) => { const nv = String(v || "").slice(0, 10); if (nv === (dDoc.head[el.dataset.k] || "")) return; el.value = nv; setHead(el.dataset.k, nv); } }));
}
function setHead(k, v) {
  const h = dDoc.head; h[k] = v;
  if ((k === "docDate" || k === "terms") && h.docDate && TERMS_DAYS[h.terms] !== undefined && KIND !== "cm") h.due = addDays(h.docDate, TERMS_DAYS[h.terms]);   // 到期日跟着付款条件走
  if (k === "cur") { h.rate = rateStr(v); h.bank = bankOf(v); }
  if (k === "invDisc") h.invDisc = v === "" ? "" : String(parseNum(v) ?? "");
  if (k === "cust") { const c = custHead(v); ["custNo", "contact", "address", "city", "postCode", "phone", "mobile", "email", "vatRegNo", "terms", "method", "salesperson", "vatBusGroup", "finTerms"]
      .forEach(x => { if (!(KIND === "rm" && x === "terms")) h[x] = c[x]; });
    if (!dDoc.lines.length && !(dWs && dWs.getData().some(lineUsed))) { h.cur = c.cur; h.rate = c.rate; h.bank = c.bank; h.location = c.location; } }
  renderHead(); if (k === "inclVat" || k === "cur") { dDoc.lines = currentLines(); buildLines(); } else { refresh(); dFactbox(); }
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

// ================= 行（同日记账的表格、键盘）=================
const DROP = { vat: ["10%", "0%"], loc: A_OPT.location, dept: ["", "销售部", "工程部", "门店"], proj: ["", "P-2026-018 金边 B 工地", "P-2026-021 暹粒酒店"], reason: ["", "损坏", "错发", "质量"] };
const dropSrc = k => k === "type" ? (T.lines.memo ? ["", "科目", "客户分类账分录", "行费用"] : ["物品", "科目"]) : DROP[k] || [];
let dHidden = new Set(COLS.map((c, x) => c.hide ? x : -1).filter(x => x >= 0));
const ItemEditor = {
  createCell(cell, v) { cell.textContent = v ?? ""; },
  updateCell(cell, v) { cell.textContent = v ?? ""; },
  openEditor(cell, v, x, y, inst) {
    cell.classList.add("editor"); cell._val = undefined;
    cell.innerHTML = `<div class="ed-wrap"><input class="ed" readonly tabindex="-1">${icon("updown")}</div>`; cell.querySelector("input").value = v ?? "";
    openPicker(cell, { grid: { cell, inst }, tabs: ["物品", "科目"], tab: inst.getData()[y][CX.type] === "科目" ? "科目" : "物品" });
  },
  closeEditor(cell, save, x, y, inst) { closePicker(); return save ? (cell._val !== undefined ? cell._val : inst.options.data[y][x]) : undefined; },
};
const rowObj = r => Object.fromEntries(COLS.map((c, x) => [c.k, r[x]]));
const lineUsed = r => !!r && ["no", "desc", "qty", "price", "amt", "docNo"].some(k => CX[k] !== undefined && !blank(r[CX[k]]));
// 单价按“价格含税”开关：关 = 不含税，开 = 含税（金额 = 含税 ÷ (1 + 税率)）
const lineCalc = r => { const o = Array.isArray(r) ? rowObj(r) : r, q = parseNum(o.qty) || 0, p = parseNum(o.price) || 0, d = parseNum(o.disc) || 0, rate = parseFloat(o.vat) / 100 || 0;
  const base = q * p, disc = base * d / 100, amt = base - disc, net = dDoc.head.inclVat ? amt / (1 + rate) : amt; return { base, disc, amt, net, vat: net * rate, gross: net * (1 + rate) }; };
// 整个单据：行合计，再按整单折扣（和单价同一口径）按比例摊到每行
function docTotals(rows) { const c = rows.map(lineCalc), sum = k => c.reduce((s, x) => s + x[k], 0), amt = sum("amt"), inv = Math.min(parseNum(dDoc.head.invDisc) || 0, amt), f = amt ? (amt - inv) / amt : 1;
  return { base: sum("base"), disc: sum("disc"), inv, net: sum("net") * f, vat: sum("vat") * f, gross: sum("gross") * f }; }
function lineProblems() {
  if (!anyEditable() || (dDoc.posted && !T.invoice)) return [];
  const out = [];
  if (dDoc.status === "open" || dDoc.edit) T.groups.forEach(g => g.fields.forEach(f => { if (f[3] && f[2] !== "ro" && !dDoc.head[f[0]]) out.push({ head: f[0], text: `${f[1]}必填` }); }));
  if (!isAmountDoc) return out;
  (dWs ? dWs.getData() : []).forEach((r, y) => { if (!lineUsed(r)) return; const o = rowObj(r);
    [["no", "编号"], ["qty", "数量"], ["price", "单价"]].forEach(([k, n]) => { if (blank(o[k])) out.push({ x: CX[k], y, text: `第 ${y + 1} 行 · ${n}必填` }); });
    const left = (a, b) => (parseNum(o.qty) || 0) - (parseNum(o[b]) || 0) < (parseNum(o[a]) || 0);
    if (CX.toShip !== undefined && CX.shipped !== undefined && left("toShip", "shipped")) out.push({ x: CX.toShip, y, text: `第 ${y + 1} 行 · 本次发货数量超过剩余数量` });
    if (CX.toRcv !== undefined && left("toRcv", "received")) out.push({ x: CX.toRcv, y, text: `第 ${y + 1} 行 · 本次退货收货数量超过剩余数量` });
    if (CX.toInv !== undefined && CX.invoiced !== undefined && left("toInv", "invoiced")) out.push({ x: CX.toInv, y, text: `第 ${y + 1} 行 · 本次开票数量超过剩余数量` }); });
  return out;
}
function colDef(c) {
  const ro = !colEditable(c), base = { title: c.k === "price" && dDoc.head.inclVat ? "单价（含税） *" : c.title, width: c.width, readOnly: ro };
  const right = { align: "right" }, mask = { mask: dDoc.head.cur === "KHR" ? "#,##0" : "#,##0.00", decimal: "." };
  if (c.calc) return { ...base, type: "text", ...right };
  if (c.type === "item" && !ro) return { ...base, type: ItemEditor };
  if (c.type === "dropdown" && !ro) return { ...base, type: "dropdown", source: dropSrc(c.k) };
  if (c.type === "calendar" && !ro) return { ...base, type: "calendar", options: { format: "YYYY-MM-DD" } };
  if (c.type === "numeric" || ["shipped", "invoiced", "received", "rcvNotInv", "qty"].includes(c.k)) return { ...base, type: "numeric", ...right, ...(["price", "amt", "remAmt", "origAmt"].includes(c.k) ? mask : {}) };
  return { ...base, type: "text" };
}
function buildLines() {
  if (dWs) { try { jspreadsheet.destroy($("dLines")); } catch (_) {} $("dLines").innerHTML = ""; }
  const rows = dDoc.lines.map(l => COLS.map(c => c.k === "correction" ? (l[c.k] ? "是" : "") : l[c.k] ?? "")), blankRow = () => COLS.map(() => "");
  if (rowsAddable()) rows.push(blankRow(), blankRow());
  if (!rows.length) rows.push(blankRow());
  dWs = jspreadsheet($("dLines"), {
    worksheets: [{ data: rows, minDimensions: [COLS.length, rows.length], editable: COLS.some(colEditable), tableOverflow: false, defaultColAlign: "left",
      allowInsertRow: rowsAddable(), allowDeleteRow: rowsAddable(), allowInsertColumn: false, allowManualInsertColumn: false, allowDeleteColumn: false, allowRenameColumn: false,
      columnSorting: false, allowComments: false, columns: COLS.map(colDef) }],
    toolbar: false,
    contextMenu: inst => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => inst.copy() }, { type: "line" }, { title: "撤销", shortcut: "Ctrl+Z", onclick: () => inst.undo() }, { title: "重做", shortcut: "Ctrl+Y", onclick: () => inst.redo() }],
    onchange: (inst, cell, x, y, v) => {
      if (dBusy || blank(v)) return; const r = inst.getData()[y], set = (k, val, force) => { if (CX[k] !== undefined && (force || blank(r[CX[k]]))) inst.setValueFromCoords(CX[k], y, val, true); };
      if (+x === CX.no && !T.lines.memo) {   // 选了编号：带出类型、描述、单位、单价（物品单价是本币，外币单据按汇率换算）、税、仓库
        const it = itemByNo(v), ac = REVENUE_ACCOUNTS.find(a => a[0] === v); dBusy = true;
        set("type", it ? "物品" : "科目", true); set("desc", it ? it.name : ac?.[1] || ""); set("unit", it ? it.unit : "项");
        if (it) { const p = it.price * docRate(dDoc.head); set("price", dDoc.head.cur === "KHR" ? Math.round(p) : Math.round(p * 100) / 100); }
        set("qty", 1); set("vat", dDoc.head.vatBusGroup === "出口（零税率）" || dDoc.head.cur === "THB" ? "0%" : "10%"); set("loc", dDoc.head.location || "金边仓"); dBusy = false;
      }
      if (+x === CX.no || +x === CX.qty) { dBusy = true; const q = inst.getData()[y][CX.qty];   // BC：本次发货 / 收货 / 开票数量默认 = 数量
        if (KIND === "order") { set("toShip", q, +x === CX.qty); set("toInv", q, +x === CX.qty); } if (KIND === "ro") { set("toRcv", q, +x === CX.qty); set("toInv", q, +x === CX.qty); } dBusy = false; }
    },
    onafterchanges: () => setTimeout(refresh, 0), oneditionend: () => setTimeout(refresh, 0),
    oninsertrow: () => setTimeout(refresh, 0), ondeleterow: () => setTimeout(refresh, 0),
    onselection: (inst, x1, y1) => { dSelY = +y1; dFactbox(); },
  })[0];
  $("dLines").classList.toggle("list", !rowsAddable());   // 不能加删行时行号上没有垃圾桶
  dHidden.forEach(x => dWs.hideColumn(x));
  refresh();
}
const dTd = (x, y) => dWs.records[y]?.[x]?.element;
function refresh() {
  if (!dWs) return;
  const data = dWs.getData(), probs = lineProblems(), cur = dDoc.head.cur;
  data.forEach((r, y) => {
    const tr = dTd(0, y)?.parentElement; if (!tr) return; const u = lineUsed(r);
    tr.classList.toggle("blank", !u);
    if (T.lines.memo) tr.classList.toggle("textline", u && !r[CX.type]);   // 开头 / 结尾文本：灰字，不算金额
    if (isAmountDoc) { const c = lineCalc(r); if (CX.amt !== undefined) dTd(CX.amt, y).textContent = u ? dm(c.net) : ""; if (CX.gross !== undefined) dTd(CX.gross, y).textContent = u ? dm(c.gross) : ""; }   // 行金额不含整单折扣（同 BC）
    ["no", "qty", "price", "toShip", "toRcv", "toInv"].forEach(k => CX[k] !== undefined && dTd(CX[k], y)?.classList.toggle("miss", probs.some(p => p.x === CX[k] && p.y === y)));
    tr.classList.toggle("err", probs.some(p => p.y === y));
  });
  const used = data.filter(lineUsed);
  let foot = `<span><b>${used.length}</b> 行</span>`;
  $("dTotals").hidden = !T.totals;
  if (isAmountDoc) {
    const T2 = docTotals(used), incl = !!dDoc.head.inclVat, total = T2.gross, neg = v => v ? "(" + dm(v) + ")" : dm(0);
    let tail = "";
    if (KIND === "invoice") { const got = dDoc.posted ? dDoc.received || 0 : 0;
      tail = dDoc.dead ? `<span>抵消</span><span class="num">${dDoc.memoNo || ""}</span><span class="strong">未收</span><span class="num strong">${dm(0)}</span>`
        : dDoc.posted ? `<span>已收</span><span class="num">${dm(got)}</span><span class="strong">未收</span><span class="num strong" style="${dDoc.status === "overdue" ? "color:var(--danger)" : ""}">${dm(Math.max(0, total - got))}</span>` : ""; }
    if (KIND === "cm" && dDoc.posted) { const rem = dDoc.status === "cancelled" ? 0 : dDoc.rem ?? total;
      tail = `<span>已核销</span><span class="num">${dm(total - rem)}</span><span class="strong">剩余金额</span><span class="num strong">${dm(rem)}</span>`; }
    $("dTotals").innerHTML = `<span>小计（${incl ? "含税" : "不含税"}）</span><span class="num">${dm(T2.base)}</span><span>折扣</span><span class="num">${neg(T2.disc)}</span>
      <span>整单折扣</span><span class="num">${neg(T2.inv)}</span><span>${incl ? "其中税额" : "税额"}</span><span class="num">${dm(T2.vat)}</span><span class="strong">含税合计</span><span class="num strong">${dm(total)} <span class="muted">${cur}</span></span>` + tail;
    foot += `<span>含税合计<b>${dm(total)}</b> ${cur}</span>`;
  } else if (T.totals === "memo") {   // BC 催款单 / 财务费用通知单的统计：剩余金额、利息、附加费、增值税、合计
    const ls = used.map(rowObj), s = f => ls.filter(f).reduce((a, l) => a + (parseNum(l.amt) || 0), 0);
    const rem = ls.filter(l => l.type === "客户分类账分录" && l.lineType !== "未到期").reduce((a, l) => a + (parseNum(l.remAmt) || 0), 0);
    const interest = s(l => l.type === "客户分类账分录" && l.lineType !== "未到期"), fee = s(l => l.type === "科目" || l.type === "行费用"), total = rem + interest + fee;
    $("dTotals").innerHTML = `<span>剩余金额</span><span class="num">${dm(rem)}</span><span>利息金额</span><span class="num">${dm(interest)}</span><span>附加费</span><span class="num">${dm(fee)}</span>
      <span>增值税金额</span><span class="num">${dm(0)}</span><span class="strong">合计</span><span class="num strong">${dm(total)} <span class="muted">${cur}</span></span>`;
    foot += `<span>${KIND === "rm" ? "附加费" : "利息"}<b>${dm(KIND === "rm" ? fee : interest)}</b> ${cur}</span>`;
  } else foot += `<span>数量合计<b>${fmt(used.reduce((a, r) => a + (parseNum(r[CX.qty]) || 0), 0), 0)}</b></span>`;   // 发货单、退货收货单没有金额
  const shown = probs.slice(0, 3).map(p => `<button class="it" data-dj="${p.head || p.x + "," + p.y}">${p.text}</button>`).join('<span class="sep"> · </span>');
  $("dFoot").innerHTML = foot + `<span class="grow"></span>`
    + (probs.length ? `<span class="issues"><span class="cnt">${icon("alert")}${probs.length} 个问题</span>${shown}${probs.length > 3 ? `<span class="sep"> · </span><span class="muted">还有 ${probs.length - 3} 条</span>` : ""}</span>`
      : anyEditable() && !(dDoc.posted && !T.invoice) ? `<span class="issues ok"><span class="cnt">${icon("ok")}没有问题</span></span>` : "");
}
$("dFoot").addEventListener("click", e => {
  const b = e.target.closest("[data-dj]"); if (!b) return; const v = b.dataset.dj;
  if (v.includes(",")) { const [x, y] = v.split(",").map(Number); jspreadsheet.current = dWs; dWs.updateSelectionFromCoords(x, y, x, y); dTd(x, y).scrollIntoView({ block: "center" }); }
  else (v === "cust" ? $("fCust") : $("dHead").querySelector(`[data-k="${v}"]`))?.focus();
});
// 行的列设置：显示 / 隐藏（样子同列表页的列设置）
function dColMenu() {
  const row = x => `<li data-x="${x}"><input type="checkbox" class="cbox" id="dc-${x}" ${dHidden.has(x) ? "" : "checked"} ${COLS[x].lock ? 'disabled title="这一列不能隐藏"' : ""}><label for="dc-${x}">${COLS[x].title.replace(" *", "")}</label>${COLS[x].lock ? icon("lock", "lock") : ""}</li>`;
  const all = COLS.map((_, x) => x);
  $("dColMenu").innerHTML = `<div class="cm-h">显示中</div><ul>${all.filter(x => !dHidden.has(x)).map(row).join("")}</ul><div class="cm-h">未显示</div><ul>${all.filter(x => dHidden.has(x)).map(row).join("") || '<div class="cm-none">没有</div>'}</ul>`
    + `<div class="cm-foot"><button data-dc="reset">恢复默认</button><span>已显示 ${all.length - dHidden.size} / ${all.length} 列</span></div>`;
}
$("dColBtn").addEventListener("click", e => { e.stopPropagation(); dColMenu(); $("dColMenu").hidden = !$("dColMenu").hidden; });
$("dColMenu").addEventListener("click", e => { e.stopPropagation(); if (e.target.closest("[data-dc='reset']")) { dHidden = new Set(COLS.map((c, x) => c.hide ? x : -1).filter(x => x >= 0)); dDoc.lines = currentLines(); buildLines(); dFactbox(); dColMenu(); } });
$("dColMenu").addEventListener("change", e => { const cb = e.target.closest(".cbox"); if (!cb) return; const x = +cb.closest("li").dataset.x;
  cb.checked ? (dHidden.delete(x), dWs.showColumn(x)) : (dHidden.add(x), dWs.hideColumn(x)); dFactbox(); dColMenu(); });
document.addEventListener("click", () => { $("dColMenu").hidden = true; document.querySelectorAll("#dActs .menu").forEach(m => m.hidden = true); });
// 行号左边 20px：垃圾桶，点两次删；最后一行按 Enter 加一行（同日记账）
$("dLines").addEventListener("mousedown", e => {
  const cell = e.target.closest("tbody td:first-child"); const disarmD = () => { if (dArmed >= 0) dTd(0, dArmed)?.parentElement.classList.remove("armed"); dArmed = -1; };
  if (!cell || !rowsAddable()) { disarmD(); return; }
  const tr = cell.parentElement, y = +tr.dataset.y, r = cell.getBoundingClientRect();
  if (e.clientX - r.left > 20 || tr.classList.contains("blank")) { disarmD(); return; }
  e.preventDefault(); e.stopPropagation();
  if (dArmed === y) { disarmD(); dWs.deleteRow(y, 1); return; }
  disarmD(); dArmed = y; tr.classList.add("armed");
}, true);
document.addEventListener("keydown", e => {
  if (e.key !== "Enter" || e.shiftKey || jspreadsheet.current !== dWs || !rowsAddable() || !$("pop").hidden) return;
  const last = dWs.getData().length - 1; if (dSelY !== last) return;
  setTimeout(() => { const now = dWs.getData().length - 1; if (now !== last || !lineUsed(dWs.getData()[last])) return; dWs.insertRow(1); dWs.updateSelectionFromCoords(CX.no, last + 1, CX.no, last + 1); }, 0);
}, true);
const currentLines = () => dWs ? dWs.getData().filter(lineUsed).map(r => { const o = rowObj(r); delete o.amt; delete o.gross; if (CX.correction !== undefined) o.correction = o.correction === "是"; return o; }) : dDoc.lines;

// ================= 信息栏（同列表页的规则：打开单据就展开；放不下先收起左边页面栏）=================
const kv = (k, v, st = "") => `<div class="kv"><span class="muted">${k}</span><span class="num" ${st ? `style="${st}"` : ""}>${v}</span></div>`;
const dl = no => `<a class="lk" href="${docUrl(no)}">${no}</a>`;
const custOpenInv = c => POSTED.filter(i => i.cust === c && i.open !== 0 && i.st !== "cancelled" && i.st !== "corrected");
const selRow = () => dWs && dSelY >= 0 && dWs.getData()[dSelY] ? rowObj(dWs.getData()[dSelY]) : null;
const FB = {
  custOpen() {
    const c = dDoc.head.cust, mine = custOpenInv(c); if (!c) return `<div class="fs muted">选好客户后显示他的余额和未收的发票</div>`;
    const s = {}; CLE.filter(e => e.cust === c).forEach(e => { const v = cleRemAt(e, "2099-12-31", false); if (v) s[e.cur] = (s[e.cur] || 0) + v; });   // 余额 = 客户分类账（含贷项、催款附加费）
    return `<div class="fs"><h5>客户 · ${c}</h5>${Object.entries(s).map(([cu, v]) => kv("余额", `${cu} <b>${fmt(v, DOC_PLACES[cu])}</b>`)).join("") || '<div class="muted">没有余额</div>'}
      ${mine.some(i => i.st === "overdue") ? kv("其中逾期", fmt(mine.filter(i => i.st === "overdue").reduce((a, i) => a + i.open, 0), DOC_PLACES[mine[0].cur]), "color:var(--danger)") : ""}</div>
      <div class="fs"><h5>未收的发票</h5>${mine.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${mine.map(i => `<tr><td>${dl(i.no)}</td><td>${i.due.slice(5)}</td><td class="num">${fmt(i.open, DOC_PLACES[i.cur])}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>`;
  },
  lineItem() { const r = selRow(); if (r && r.type === "物品" && itemByNo(r.no)) return aLineItem(r.no);
    return `<div class="fs"><h5>这一行</h5><div class="muted">${r && r.no ? "这一行不是物品" : "选中一行物品看库存和单价"}</div></div>`; },
  custStats: () => dDoc.head.cust ? aCustStats(custCode(dDoc.head.cust)) : "",
  custDetails: () => dDoc.head.cust ? aCustDetails(custCode(dDoc.head.cust)) : `<div class="fs muted">选好客户后显示客户详细信息</div>`,
  salesHist: () => dDoc.head.cust ? aSalesHist(custCode(dDoc.head.cust)) : "",
  shipLinks() {   // 发货单：来源和去向
    const s = SHIPMENTS.find(x => x.no === dDoc.no), o = dDoc.head.orderNo, oRow = ORDERS.find(x => x.no === o), inv = s?.invNo;
    return `<div class="fs"><h5>来源和去向</h5>${kv("订单", oRow ? dl(o) : o ? `${o}（已全部开票，订单已删除）` : "—")}${kv("发票", inv ? dl(inv) : "还没开票")}
      ${kv("包裹追踪号", dDoc.head.tracking || "—")}</div>`;
  },
  applies() {   // 贷项通知单：核销到哪张发票
    const no = dDoc.head.appliesNo, i = POSTED.find(x => x.no === no);
    return `<div class="fs"><h5>核销到</h5>${i ? `${kv("发票", dl(no))}${kv("含税金额", fmt(i.gross, DOC_PLACES[i.cur]) + " " + i.cur)}${kv("未收", fmt(i.open, DOC_PLACES[i.cur]))}` : '<div class="muted">没有核销单据（过账后留着剩余金额，等退款或核销下一张发票）</div>'}</div>`;
  },
  credits() { const l = CM_POSTED.filter(m => m.cust === dDoc.head.cust && m.rem && m.st !== "cancelled" && m.no !== dDoc.no);
    return `<div class="fs"><h5>未用完的贷项</h5>${l.length ? l.map(m => kv(dl(m.no), fmt(m.rem, DOC_PLACES[m.cur]) + " " + m.cur)).join("") : '<div class="muted">没有</div>'}</div>`; },
  returns() { const l = RR_POSTED.filter(r => r.cust === dDoc.head.cust);
    return `<div class="fs"><h5>这个客户的退货收货</h5>${l.length ? l.map(r => kv(dl(r.no), `${r.date.slice(5)} · ${r.memoNo ? "已开票" : "未开票"}`)).join("") : '<div class="muted">没有</div>'}</div>`; },
  rrLinks() { const ro = dDoc.head.returnOrder, has = RO_DRAFTS.some(r => r.no === ro);
    return `<div class="fs"><h5>来源和去向</h5>${kv("退货单", has ? dl(ro) : `${ro || "—"}${ro ? "（已全部开票，退货单已删除）" : ""}`)}${kv("贷项通知单", dDoc.memoNo ? dl(dDoc.memoNo) : "还没开票")}</div>`; },
  cleEntry() {   // BC Customer Ledger Entry FactBox：选中行那条客户分类账分录
    const r = selRow();
    if (r && r.type === "客户分类账分录") { const i = POSTED.find(x => x.no === r.docNo), cur = dDoc.head.cur;
      return `<div class="fs"><h5>客户分类账分录 · ${r.docNo}</h5>${kv("单据", i ? dl(r.docNo) : r.docNo)}${kv("到期日", r.due || "—")}${kv("原始金额", dm(parseNum(r.origAmt) || 0, cur))}${kv("剩余金额", dm(parseNum(r.remAmt) || 0, cur))}${kv("上次催款级别", r.level || "—")}</div>`; }
    return FB.custOverdue() + `<div class="fs muted">选中一行客户分类账分录看详细</div>`;
  },
  custOverdue() { const l = custOpenInv(dDoc.head.cust).filter(i => i.st === "overdue");
    return `<div class="fs"><h5>逾期的发票 · ${dDoc.head.cust || "—"}</h5>${l.length ? l.map(i => kv(dl(i.no), `${i.due.slice(5)} 到期 · ${fmt(i.open, DOC_PLACES[i.cur])}`)).join("") : '<div class="muted">没有</div>'}</div>`; },
  finTerms() { const t = FIN_CHARGE_TERMS.find(x => x.code === dDoc.head.finTerms);
    return `<div class="fs"><h5>财务费用条件</h5>${t ? `${kv("代码", t.code)}${kv("利率", t.interestRate + "%")}${kv("利息期间", t.interestPeriodDays + " 天")}${kv("计算方法", t.method)}${kv("宽限期", t.grace)}${kv("到期日计算", t.dueCalc)}` : '<div class="muted">客户没有设财务费用条件</div>'}</div>`; },
};
const dFbKey = () => "ledgerline.factbox.单据." + KIND;
function dFbStored() { try { return localStorage.getItem(dFbKey()); } catch (_) { return null; } }
function dFbFits() {
  const need = 36 + COLS.reduce((s, c, x) => s + (dHidden.has(x) ? 0 : c.width || 0), 0);
  return need <= $("docFrame").querySelector(".pagebody").clientWidth - 280 - 12;
}
function dFactbox() {
  const m = dFbStored(), want = m ? m === "open" : true, side = $("subnavD"); $("dFbAuto").hidden = !m;
  if (want && !dFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; }
  if (side.dataset.auto && (!want || !dFbFits())) { side.classList.remove("closed"); delete side.dataset.auto; }   // 收起页面栏也放不下，就不收
  setFb($("fbD"), want && dFbFits());
  $("fbDBody").innerHTML = (T.factbox || []).map(k => FB[k] ? FB[k]() : "").join("");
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

// ================= 页头：面包屑、标题 + 状态点、按状态给动作 =================
const listUrl = () => DOC_LIST_URL[KIND] + (dDoc.posted && !DOC_LIST_URL[KIND].includes("side=") && KIND !== "shipment" && KIND !== "rr" ? "&side=posted" : "");
const dMore = items => items.length ? `<span class="dd"><button class="btn outline icon" data-dmore aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${items.map(([a, t, red]) => `<button data-da="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>` : "";
const btnHtml = ([a, t, style]) => `<button class="btn ${style === "primary" ? "" : "outline"}" data-da="${a}">${a === "print" ? icon("printer") : a === "post" || a === "issue" ? icon("check") : ""}${t}</button>`;
function invoiceActs() {   // 销售发票：原来的按钮（已过账的“修改”是方案 B）
  if (dDoc.dead) return btnHtml(["print", "打印"]) + dMore([["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"]]);
  if (dDoc.posted && dDoc.edit) return btnHtml(["cancel", "取消"]) + btnHtml(["save", "保存", "primary"]);
  if (dDoc.posted) return btnHtml(["edit", "修改"]) + btnHtml(["print", "打印"]) + btnHtml(["receive", "收款", "primary"])
    + dMore([["delete", "删除", true], ["credit", "开贷项通知单"], ["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"], ["email", "发邮件"]]);
  if (dDoc.status === "pending") return btnHtml(["print", "打印"]) + dMore([["cancelapprove", "取消审批请求"], ["copy", "复制"]]);
  return btnHtml(["preview", "预览过账"]) + (dDoc.status === "released" ? btnHtml(["reopen", "取消发布"]) : btnHtml(["release", "发布"])) + btnHtml(["print", "打印"]) + btnHtml(["post", "过账", "primary"])
    + dMore([["copy", "复制"], ["delete", "删除", true], ["approve", "发送审批"], ["email", "发邮件"]]);
}
function noteHtml() {
  if (dDoc.missing) return `样张里没有 ${dDoc.missing}，打开的是 ${dDoc.no}`;
  if (dDoc.unknown) return "刚生成的单据（样张里没有它的内容）";
  if (dDoc.fromNote) return dDoc.fromNote;
  if (KIND === "invoice") return dDoc.dead ? (dDoc.status === "corrected" ? `已更正为 ${dl(dDoc.newNo)}` : `已取消（${dDoc.memoNo} 抵消）`)
    : dDoc.edit ? "修改中：到期日、付款方式、备注等直接保存；改了别的，保存后生成新发票" : dDoc.status === "released" ? "已发布，要改先取消发布" : dDoc.status === "pending" ? "等审批，审批完才能改" : "";
  if (dDoc.edit) return T.note?.edit || "";
  if (KIND === "cm" && dDoc.status === "cancelled") return `已取消（冲回发票 ${dDoc.newNo ? dl(dDoc.newNo) : "—"}）`;
  if (KIND === "quote" && dDoc.status !== "pending" && dDoc.head.validTo && dDoc.head.validTo < TODAY) return T.note.expired;
  return T.note?.[dDoc.status] || "";
}
function renderTop() {
  const [cls, label] = T.st[dDoc.status] || ["posted", dDoc.status], title = dDoc.posted ? T.postedTitle || T.title : T.title;
  $("dCrumbs").innerHTML = `<a href="${listUrl()}">${T.list}</a>${icon("right")}<span class="here">${dDoc.no}</span>`;
  $("dTitle").innerHTML = `${dDoc.no}<small>${title}</small>`; document.title = `${dDoc.no} · ${title} · Ledgerline`;
  $("dBadge").className = "badge " + cls; $("dBadge").textContent = label;
  $("dNote").innerHTML = noteHtml();
  let html;
  if (T.invoice) html = invoiceActs();
  else { const key = dDoc.edit ? "edit" : dDoc.status, a = T.acts[key] || (dDoc.posted && T.acts.posted) || Object.values(T.acts)[0]; html = a.btn.map(btnHtml).join("") + dMore(a.more); }
  $("dActs").innerHTML = html; paintIcons($("dActs"));
}
function renderAll() { renderTop(); renderHead(); buildLines(); dFactbox(); }
$("dActs").addEventListener("click", e => { const b = e.target.closest("[data-dmore]"); if (!b) return; e.stopPropagation(); const m = b.nextElementSibling; m.hidden = !m.hidden; });

// ================= 对话框：一行确认 / 一句话提示 / 过账预览 =================
function dDialog(html, buttons) {
  const ov = $("docDlg");
  ov.innerHTML = `<div class="dialog" role="dialog" aria-modal="true" style="max-width:${html.includes("<table") ? 520 : 380}px">${html}<div class="foot">${buttons.map(([k, t, cls]) => `<button class="btn ${cls || "outline"}" data-dlg="${k}">${t}</button>`).join("")}</div></div>`;
  ov.hidden = false;
  return new Promise(res => { ov.onclick = ev => { const b = ev.target.closest("[data-dlg]"); if (b || ev.target === ov) { ov.hidden = true; res(b ? b.dataset.dlg : "cancel"); } }; });
}
const ask = (line, ok = "确定", danger = false) => dDialog(`<div><h4>${line}</h4></div>`, [["cancel", "取消"], ["ok", ok, danger ? "danger" : ""]]).then(r => r === "ok");
const tHtml = html => { toast(""); $("toastText").innerHTML = html; };
// BC 拒绝的事：一句话 + 一个按钮（没有按钮就只有“知道了”）
async function dNotice([line, act, label]) {
  const r = await dDialog(`<p class="notice-line">${icon("alert")}<span><b>${dDoc.no}</b>：${line}</span></p>`, act ? [["cancel", "知道了", "ghost"], [act, label]] : [["cancel", "知道了"]]);
  if (r !== "cancel") go(r);
}
// 跳到别的单据（开贷项通知单、复制成发票、开销售退货单……）
function go(act) {
  const h = dDoc.head, c = "&cust=" + encodeURIComponent(h.cust || "");
  const to = { credit: `page-document.html?doc=cm&new=1&from=${dDoc.no}`, copyinv: `page-document.html?new=1&fromcm=${dDoc.no}`, return: `page-document.html?doc=ro&new=1&fromship=${dDoc.no}${c}`,
    customer: `page-customer-card.html?no=${custCode(h.cust)}`, custentries: `page-cust-ledger.html?cust=${encodeURIComponent(h.cust || "")}`, entries: `page-cust-ledger.html?cust=${encodeURIComponent(h.cust || "")}`,
    showinv: h.appliesNo ? docUrl(h.appliesNo) : null, shipments: "page-list.html?l=orders&side=posted", invoices: "page-list.html?l=invoices&side=posted",
    repstatement: "page-cust-detail.html", reptrial: "page-cust-detail.html" }[act];
  if (to) location.href = to; else toast("样张不做事");
}
const dBlock = verb => dDoc.received > 0 ? [`这张发票已收款，先撤销收款再${verb}`, "unapply", "撤销收款"]
  : dDoc.head.postDate <= DOC_LOCKED_UNTIL ? ["这个月已结账，请开贷项通知单调整", "credit", "开贷项通知单"] : null;
const usedLines = () => currentLines();
const sumBy = (ls, k) => ls.reduce((a, l) => a + (parseNum(l[k]) || 0), 0);
async function doPost() {
  if (dDoc.status === "pending") { dNotice(["等审批，审批完才能过账"]); return; }
  const n = lineProblems().length; if (n) { toast(`还有 ${n} 个问题，改好再过账`, true); return; }
  const ls = usedLines(); if (!ls.length) { toast("没有行，不能过账", true); return; }
  if (KIND === "invoice") { tHtml(`已过账为 ${NEXT_POSTED.invoice}（样张不改数据）`); return; }
  if (KIND === "cm") { tHtml(`已过账为 ${NEXT_POSTED.cm}${dDoc.head.appliesNo ? `，已核销 ${dl(dDoc.head.appliesNo)}` : ""}（样张不改数据）`); return; }
  // 订单：发货 / 开票 / 发货并开票；退货单：收货 / 开票 / 收货并开票（BC 原样三个选项）
  const order = KIND === "order", got = order ? "shipped" : "received", todo = order ? "toShip" : "toRcv";
  const allDone = ls.every(l => (+l[got] || 0) >= (+l.qty || 0));
  const opts = allDone ? T.post.options.filter(o => o[0] === "invoice").map(o => [o[0], o[1], "primary"]) : T.post.options;
  const r = await dDialog(`<div><h4>${T.post.ask(dDoc.no)}</h4>${allDone ? `<div class="desc">已全部${order ? "发货" : "收货"}，只剩开票</div>` : ""}</div>`, [["cancel", "取消"], ...opts.map(([k, t, p]) => [k, t, p === "primary" ? "" : "outline"])]);
  if (r === "cancel") return;
  const ship = r !== "invoice", inv = r !== (order ? "ship" : "receive");
  const canInv = ls.reduce((a, l) => a + Math.max(0, (+l[got] || 0) + (ship ? +l[todo] || 0 : 0) - (+l.invoiced || 0)), 0);
  if (inv && sumBy(ls, "toInv") > canInv) { dNotice([order ? "本次开票数量超过已发货未开票的数量，先发货" : "本次开票数量超过已收货未开票的数量，先收货"]); return; }
  if (ship && !sumBy(ls, todo)) { dNotice([order ? "本次发货数量都是 0，没有可发的" : "本次退货收货数量都是 0，没有可收的"]); return; }
  ls.forEach(l => { if (ship) { l[got] = (+l[got] || 0) + (+l[todo] || 0); l[todo] = 0; } if (inv) { l.invoiced = (+l.invoiced || 0) + (+l.toInv || 0); l.toInv = Math.max(0, (+l[got] || 0) - l.invoiced); } });
  if (ship) ls.forEach(l => l[todo] = Math.max(0, (+l.qty || 0) - (+l[got] || 0)));
  const nos = [ship && (order ? NEXT_POSTED.shipment : NEXT_POSTED.rr), inv && (order ? NEXT_POSTED.order : NEXT_POSTED.cm)].filter(Boolean);
  dDoc.lines = ls; dDoc.status = "released";   // BC 过账时自动发布
  const done = ls.every(l => (+l[got] || 0) >= (+l.qty || 0) && (+l.invoiced || 0) >= (+l.qty || 0));
  renderAll();
  tHtml(`已过账为 ${nos.map(n => `<a class="lk" href="${order ? (n.startsWith("PSS") ? "page-list.html?l=orders&side=posted" : "page-list.html?l=invoices&side=posted") : (n.startsWith("PRR") ? "page-list.html?l=returns&side=posted" : "page-list.html?l=crmemos&side=posted")}">${n}</a>`).join("、")}`
    + (done ? `；全部${order ? "发货" : "收货"}并开票，${T.title}已删除（BC 同）` : ""));
}
function postPreview() {
  const T2 = docTotals(usedLines()), h = dDoc.head, cr = KIND === "cm" || KIND === "ro", row = (a, d, c) => `<tr><td>${a}</td><td class="num">${d ? dm(d) : ""}</td><td class="num">${c ? dm(c) : ""}</td></tr>`;
  const ar = `1122 应收账款 · ${h.cust || "（客户）"}`, rev = "6001 主营业务收入", vat = "2221 应交税费 · 增值税";
  const body = cr ? row(rev, T2.net, 0) + (T2.vat ? row(vat, T2.vat, 0) : "") + row(ar, 0, T2.net + T2.vat) : row(ar, T2.net + T2.vat, 0) + row(rev, 0, T2.net) + (T2.vat ? row(vat, 0, T2.vat) : "");
  return dDialog(`<div><h4>预览过账 · ${dDoc.no}</h4><div class="desc">过账后会生成下面的分录（${h.cur}）${KIND === "order" ? "；发货本身不记总账，开票时记" : ""}</div></div>
    <div class="tablebox"><table class="tbl"><thead><tr><th>科目</th><th class="num">借方</th><th class="num">贷方</th></tr></thead><tbody>${body}</tbody></table></div>`, [["cancel", "关闭"], ["post", "过账"]]);
}
// 已过账 · 删除（界面只说删；后台照 BC）
async function deletePosted() {
  const h = dDoc.head;
  if (KIND === "invoice") { const bl = dBlock("删"); if (bl) { dNotice(bl); return; } if (await ask(`删除 ${dDoc.no}？`, "删除", true)) tHtml(`已删除 · <a class="lk" href="${listUrl()}">回到列表</a>`); return; }
  if (KIND === "shipment") {   // = BC 撤销发货（codeunit 5815）
    if (dDoc.status === "invoiced" || dDoc.status === "partinv" || dDoc.lines.some(l => +l.invoiced)) { dNotice(T.block.invoiced); return; }
    if (h.postDate <= DOC_LOCKED_UNTIL) { dNotice(T.block.locked); return; }
    if (!(await ask(`删除 ${dDoc.no}？`, "删除", true))) return;
    dDoc.lines = [...dDoc.lines, ...dDoc.lines.filter(l => !l.correction).map(l => ({ ...l, qty: -l.qty, correction: true }))]; dDoc.status = "undone"; renderAll(); toast("已删除"); return;
  }
  if (KIND === "cm") {   // = BC 取消（codeunit 1339 Cancel Posted Sales Cr. Memo）
    const inv = POSTED.find(i => i.no === h.appliesNo), applied = (dDoc.gross ?? 0) - (dDoc.rem ?? 0);
    if (!dDoc.corrective) { dNotice(["这张贷项通知单不是冲发票开的，不能删除，请开一张发票冲回", "copyinv", "复制成发票"]); return; }
    if (h.postDate <= DOC_LOCKED_UNTIL) { dNotice(["这个月已结账，请开一张发票冲回", "copyinv", "复制成发票"]); return; }
    if (!inv || (dDoc.rem && applied)) { dNotice(["这张贷项通知单已核销，先撤销核销再删", "unapply", "撤销核销"]); return; }
    if (!(await ask(`删除 ${dDoc.no}？${inv.no} 会恢复为未收`, "删除", true))) return;
    // 1. 撤销贷项通知单和原发票的核销 → 原发票未收恢复为含税金额，不再是“已取消 / 已更正”
    Object.assign(inv, { open: inv.gross, st: inv.due < TODAY ? "overdue" : "unpaid", memoNo: undefined, newNo: undefined });
    // 2. 按贷项通知单复制一张发票（核销单据 = 这张贷项通知单）并过账 → 贷项通知单剩余 0，标“已取消”
    Object.assign(dDoc, { status: "cancelled", newNo: NEXT_POSTED.cancelInv, rem: 0 }); dDoc.head.cancelledTxt = "是";
    renderAll(); tHtml(`已删除（冲回发票 ${NEXT_POSTED.cancelInv}）· ${dl(inv.no)} 恢复为未收`); return;
  }
  if (KIND === "rr") {   // = BC 撤销退货收货（codeunit 5816）
    if (dDoc.memoNo || dDoc.status === "invoiced") { dNotice([`已开贷项通知单 ${dDoc.memoNo}，不能删除`]); return; }
    if (await ask(`删除 ${dDoc.no}？${h.returnOrder} 回到未收货`, "删除", true)) tHtml(`已删除 · <a class="lk" href="${listUrl()}">回到列表</a>`); return;
  }
  if (KIND === "rm" || KIND === "fc") {   // = BC 取消已发出的催款单 / 财务费用通知单（codeunit 1393 / 1395）
    if (dDoc.status !== "issued") return;
    const higher = KIND === "rm" && RM_ISSUED.find(x => x.cust === h.cust && x.st === "issued" && x.level > (+h.level || 0) && x.date > h.postDate);
    if (higher) { dNotice([`先删除 ${higher.no}（更高一级）`]); return; }
    if (!(await ask(`删除 ${dDoc.no}？${KIND === "rm" ? "附加费" : "利息"}会冲回`, "删除", true))) return;
    dDoc.status = "canceled"; dDoc.head.canceledTxt = "是"; renderAll(); toast("已删除");
  }
}
$("dActs").addEventListener("click", async e => {
  const b = e.target.closest("[data-da]"); if (!b) return; const a = b.dataset.da; b.closest(".menu")?.setAttribute("hidden", "");
  if (a === "post") { doPost(); return; }
  if (a === "preview") { if (!isAmountDoc) { toast("预览过账（样张不做事）"); return; } if ((await postPreview()) === "post") doPost(); return; }
  if (a === "release" || a === "reopen") { dDoc.lines = currentLines(); dDoc.status = a === "release" ? "released" : "open"; renderAll(); toast(a === "release" ? "已发布" : "已取消发布"); return; }
  if (a === "issue") { if (!usedLines().length) { toast("没有行，不能发出", true); return; } tHtml(`已发出为 <a class="lk" href="${listUrl()}&side=posted">${NEXT_POSTED[KIND]}</a>`); return; }
  if (a === "suggest") { toast(KIND === "rm" ? "已按催款条件和级别重算行（样张不改数据）" : "已按财务费用条件重算利息（样张不改数据）"); return; }
  if (a === "makeorder" || a === "makeinvoice") {
    if (dDoc.status === "pending") { dNotice([`等审批，审批完才能生成${a === "makeorder" ? "订单" : "发票"}`]); return; }
    if (KIND === "blanket") {   // BC 87：只带本次发货数量 > 0 的行；不能超过 数量 − 已发货
      const ls = currentLines(), pick = ls.filter(l => +l.toShip > 0);
      if (!pick.length) { dNotice(["行上的本次发货数量都是 0，先填要发的数量"]); return; }
      const over = ls.findIndex(l => +l.toShip > (+l.qty || 0) - (+l.shipped || 0)); if (over >= 0) { dNotice([`第 ${over + 1} 行的本次发货数量超过剩余数量（数量 − 已发货）`]); return; }
      if (!(await ask("从框架订单生成订单？"))) return;
      ls.forEach(l => l.toShip = 0); dDoc.lines = ls; renderAll(); tHtml(`已生成订单 <a class="lk" href="${docUrl(NEXT_NO.order)}&cust=${encodeURIComponent(dDoc.head.cust)}">${NEXT_NO.order}</a>（${pick.length} 行）`); return;
    }
    const toOrder = a === "makeorder", n = toOrder ? NEXT_NO.order : NEXT_NO.invoice;
    if (!(await ask(`把 ${dDoc.no} 转为${toOrder ? "订单" : "发票"}？`))) return;
    tHtml(`已生成${toOrder ? "订单" : "发票"} <a class="lk" href="${docUrl(n)}&cust=${encodeURIComponent(dDoc.head.cust)}">${n}</a>；报价已归档并删除（BC 同）`); return;
  }
  if (a === "delete") {
    if (dDoc.posted) { deletePosted(); return; }
    if (await ask(`删除 ${dDoc.no}？`, "删除", true)) tHtml(`已删除 · <a class="lk" href="${listUrl()}">回到列表</a>`); return;
  }
  if (a === "edit") { dDoc.lines = currentLines(); dDoc.edit = true; dSnap = JSON.stringify({ head: dDoc.head, lines: dDoc.lines }); renderAll(); return; }
  if (a === "cancel") { const s = JSON.parse(dSnap); Object.assign(dDoc, { head: s.head, lines: s.lines, edit: false }); renderAll(); return; }
  if (a === "save") {
    const s = JSON.parse(dSnap), changed = Object.keys(dDoc.head).filter(k => (dDoc.head[k] ?? "") !== (s.head[k] ?? "")), linesChanged = JSON.stringify(currentLines()) !== JSON.stringify(s.lines);
    if (!changed.length && !linesChanged) { dDoc.edit = false; renderAll(); toast("没有改动"); return; }
    if (!linesChanged && changed.every(k => (T.direct || []).includes(k))) { dDoc.lines = currentLines(); dDoc.edit = false; renderAll(); toast("已保存"); return; }
    // 只有发票走到这里（方案 B：改了别的生成新发票）
    const bl = dBlock("改"); if (bl) { dNotice(bl); return; }
    dDoc.lines = currentLines(); Object.assign(dDoc, { no: NEXT_POSTED.invoice, edit: false, received: 0, status: dDoc.head.due < TODAY ? "overdue" : "unpaid" });
    renderAll(); tHtml(`已保存为 ${NEXT_POSTED.invoice}`); return;
  }
  if (a === "prepinv") { toast("预付款发票以后做"); return; }
  if (["credit", "copyinv", "return", "customer", "custentries", "entries", "showinv", "shipments", "invoices", "repstatement", "reptrial"].includes(a)) { go(a); return; }
  toast(`${b.textContent.trim()}（样张不做事）`);
});

renderAll();
if (dDoc.edit) dSnap = JSON.stringify({ head: dDoc.head, lines: currentLines() });   // ?edit=1 直接进修改
paintIcons();

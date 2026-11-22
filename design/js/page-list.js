// 列表页：销售发票（未过账 | 已过账），只读的 Jspreadsheet。数据在 data/invoices.js
const dead = i => i.st === "cancelled" || i.st === "corrected";   // 已取消、已更正：被贷项通知单抵消了
const PLACES = { USD: 2, KHR: 0, THB: 2 };
const PAGES = {
  draft: { label: "未过账", rows: DRAFTS,
    st: { open: ["draft", "未发布"], released: ["posted", "已发布"], pending: ["warning", "待审批"] },
    stFilter: { open: ["未发布", i => i.st === "open"], released: ["已发布", i => i.st === "released"], pending: ["待审批", i => i.st === "pending"] },
    cols: [{ k: "st", title: "状态", width: 64, lock: true }, { k: "no", title: "单据编号", width: 76, lock: true }, { k: "date", title: "单据日期", width: 82 },
      { k: "due", title: "到期日", width: 82 }, { k: "cust", title: "客户", width: 130 }, { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 96, num: true }, { k: "gross", title: "含税金额", width: 96, num: true },
      { k: "ref", title: "外部单据编号", width: 96, hide: true }, { k: "memo", title: "描述", width: 140, hide: true }],
    acts: `<button class="btn outline" data-ls="post"><i data-i="check"></i>过账</button><button class="btn outline" data-ls="release">发布</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn" data-ls="new"><i data-i="plus"></i>新建</button>`,
    more: [["preview", "预览过账"], ["reopen", "取消发布"], ["copy", "复制"], ["delete", "删除", true], ["approve", "发送审批"], ["email", "发邮件"]],
    bulk: [["post", "过账"], ["release", "发布"], ["reopen", "取消发布"], ["print", "打印"], ["delete", "删除", true]], sums: ["amt", "gross"] },
  posted: { label: "已过账", rows: POSTED,
    st: { unpaid: ["posted", "未收"], partial: ["warning", "部分收款"], paid: ["success", "已收清"], overdue: ["danger", "逾期"], cancelled: ["posted", "已取消"], corrected: ["posted", "已更正"] },
    stFilter: { overdue: ["逾期", i => !dead(i) && i.open !== 0 && i.due < TODAY], open: ["未收清", i => !dead(i) && i.open !== 0], paid: ["已收清", i => !dead(i) && i.open === 0],
      cancelled: ["已取消", i => i.st === "cancelled"], corrected: ["已更正", i => i.st === "corrected"] },
    cols: [{ k: "st", title: "状态", width: 72, lock: true }, { k: "no", title: "单据编号", width: 82, lock: true }, { k: "date", title: "过账日期", width: 82 },
      { k: "due", title: "到期日", width: 82 }, { k: "cust", title: "客户", width: 116 }, { k: "cur", title: "币种", width: 44 }, { k: "amt", title: "金额", width: 92, num: true }, { k: "gross", title: "含税金额", width: 92, num: true },
      { k: "open", title: "未收", width: 92, num: true }, { k: "src", title: "原单据编号", width: 90, hide: true }, { k: "memo", title: "描述", width: 140, hide: true }],
    acts: `<button class="btn" data-ls="receive">收款</button><button class="btn outline" data-ls="edit">修改</button><button class="btn outline" data-ls="print"><i data-i="printer"></i>打印</button><button class="btn outline" data-ls="export"><i data-i="download"></i>导出</button>`,
    more: [["delete", "删除", true], ["credit", "开贷项通知单"], ["copy", "复制"], ["entries", "查找分录"], ["custentries", "客户分录"], ["email", "发邮件"]],
    bulk: [["receive", "收款"], ["edit", "修改"], ["print", "打印"], ["export", "导出"], ["delete", "删除", true]], sums: ["amt", "gross", "open"] },
};
const ACT_TEXT = { post: "过账", release: "发布", reopen: "取消发布", print: "打印", export: "导出到 Excel", credit: "开贷项通知单", receive: "收款", new: "新建发票（草稿）", preview: "预览过账",
  copy: "复制成新草稿", approve: "发送审批", email: "发邮件", entries: "查找分录", custentries: "客户分录" };
const moreHtml = items => `<span class="dd"><button class="btn outline icon" data-more-acts aria-label="更多"><i data-i="more"></i></button><div class="menu" hidden>${items.map(([a, t, red]) => `<button data-ls="${a}" class="${red ? "dangerous" : ""}">${t}</button>`).join("")}</div></span>`;
let lsPage = "draft", LS, lsOrder, lsHidden, lsPicked = new Set(), lsAnchor = null, lsWs = null, lsRows = [], lsFromRowNum = false;
const P = () => PAGES[lsPage], lcol = k => P().cols.find(c => c.k === k), lidx = k => lsOrder.indexOf(k);
const money = (n, cur) => fmt(n, PLACES[cur] ?? 2);
const PERIODS = { 全部: () => true, 本月: i => i.date.startsWith("2026-11"), 上月: i => i.date.startsWith("2026-10"), 今年: i => i.date.startsWith("2026"),
  custom: i => (!LS.from || i.date >= LS.from) && (!LS.to || i.date <= LS.to) };
function lsReset() { LS = { q: LS?.q ?? "", period: LS?.period ?? "全部", from: LS?.from ?? "", to: LS?.to ?? "", cust: LS?.cust ?? [], cur: LS?.cur ?? [], st: [], sortK: null, sortDir: 1 };
  lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsPicked = new Set(); lsAnchor = null; }
// 共同的筛选（日期、客户、币种、搜索）；状态只对当前这一边
function lsBase(page = lsPage) {
  // 同一个筛选里是“或”，不同筛选之间是“且”
  const q = LS.q.trim().toLowerCase(), stf = page === lsPage ? LS.st.map(v => PAGES[page].stFilter[v][1]) : [];
  return PAGES[page].rows.filter(i => PERIODS[LS.period](i) && (!LS.cust.length || LS.cust.includes(i.cust)) && (!LS.cur.length || LS.cur.includes(i.cur)) && (!stf.length || stf.some(f => f(i)))
    && (!q || [i.no, i.cust, i.ref, i.src].join(" ").toLowerCase().includes(q)));
}
function lsList() {
  const list = lsBase(), k = LS.sortK, num = k && lcol(k).num;
  const cmp = (a, b) => (a > b ? 1 : a < b ? -1 : 0);
  if (k) list.sort((a, b) => (num ? cmp(a.cur, b.cur) || cmp(a[k], b[k]) : cmp(a[k], b[k])) * LS.sortDir);   // 金额：先币种，再金额
  return list;
}
function lsBuild() {
  if (lsWs) { try { jspreadsheet.destroy($("g3")); } catch (_) {} $("g3").innerHTML = ""; }
  lsWs = jspreadsheet($("g3"), {
    worksheets: [{ data: [lsOrder.map(() => "")], columns: lsOrder.map(k => ({ title: lcol(k).title, width: lcol(k).width, type: lcol(k).num ? "numeric" : "text", align: lcol(k).num ? "right" : "left" })),
      editable: false, columnDrag: true, columnSorting: false, allowInsertRow: false, allowManualInsertRow: false, allowDeleteRow: false, allowInsertColumn: false,
      allowManualInsertColumn: false, allowDeleteColumn: false, allowRenameColumn: false, allowComments: false, defaultColAlign: "left" }],
    toolbar: false,
    contextMenu: (inst, x, y) => [{ title: "复制", shortcut: "Ctrl+C", onclick: () => inst.copy() }, { title: "打开单据", onclick: () => y !== null && openInv(lsRows[y]?.no) }],
    onselection: (inst, x1, y1, x2, y2) => { if (lsFromRowNum) return; lsPicked = new Set(lsRows.slice(Math.min(+y1, +y2), Math.max(+y1, +y2) + 1).map(i => i.no)); lsAnchor = lsRows[+y1]?.no; lsPaint(); },
    onmovecolumn: (inst, from, to) => { lsOrder.splice(+to, 0, lsOrder.splice(+from, 1)[0]); setTimeout(() => { lsRender(); lsColMenuRefresh(); }, 0); },
  })[0];
  lsRender();
}
// 未过账 | 已过账：换数据和列，记住上次那一边
const SIDE_KEY = "ledgerline.salesinvoice.side";
function lsOpenPage(page) {
  lsPage = page; lsReset();
  try { localStorage.setItem(SIDE_KEY, page); } catch (_) {}
  $("lsActs").innerHTML = P().acts + moreHtml(P().more); paintIcons($("lsActs"));
  $("lsColMenu").hidden = true; lsBuild();
}
function lsRender() {
  lsRows = lsList();
  lsPicked = new Set([...lsPicked].filter(no => lsRows.some(i => i.no === no)));
  $("lsSide").innerHTML = Object.keys(PAGES).map(p => `<button role="tab" aria-selected="${p === lsPage}" class="${p === lsPage ? "on" : ""}" data-side="${p}">${PAGES[p].label}<small>${lsBase(p).length}</small></button>`).join("");
  const any = LS.period !== "全部" || LS.cust.length || LS.cur.length || LS.st.length || LS.q;
  $("lsChips").innerHTML = CHIPS.map(([k, label]) => chipHtml(k, label)).join("") + (any ? `<button class="btn link xs" data-ls="clear" style="flex-shrink:0">清除全部</button>` : "");
  fitChips();
  const empty = !lsRows.length;
  $("g3").hidden = empty; $("lsEmpty").hidden = !empty;
  if (!empty) {
    lsWs.setData(lsRows.map(i => lsOrder.map(k => i[k] ?? "")));
    lsOrder.forEach((k, x) => lsHidden.has(k) ? lsWs.hideColumn(x) : lsWs.showColumn(x));
    lsWs.headers.forEach((h, x) => { h.classList.toggle("sort-asc", lsOrder[x] === LS.sortK && LS.sortDir > 0); h.classList.toggle("sort-desc", lsOrder[x] === LS.sortK && LS.sortDir < 0); });
    lsRows.forEach((i, y) => {
      const td = k => lsWs.records[y]?.[lidx(k)]?.element; if (!td("no")) return;
      td("st").innerHTML = `<span class="badge ${P().st[i.st][0]}">${P().st[i.st][1]}</span>`;
      td("no").innerHTML = `<a class="doclink" data-no="${i.no}">${i.no}</a>`;
      td("amt").textContent = money(i.amt, i.cur);
      if (td("gross")) td("gross").textContent = money(i.gross, i.cur);
      if (td("open")) {
        td("open").style.color = i.st === "overdue" ? "var(--danger)" : "";
        if (i.st === "corrected") td("open").innerHTML = `<a class="lk" data-no="${i.newNo}" title="已更正为 ${i.newNo}（${i.memoNo} 冲掉原发票）">→ ${i.newNo}</a>`;
        else if (i.st === "cancelled") td("open").innerHTML = `<span class="muted" title="${i.memoNo} 整张抵消">${i.memoNo} 抵消</span>`;
        else td("open").textContent = money(i.open, i.cur);
      }
      ["amt", "gross"].forEach(k => { if (td(k)) td(k).style.textDecoration = dead(i) ? "line-through" : ""; });
    });
  }
  lsPaint();
}
function sums(list, k) { const m = {}; list.filter(i => !dead(i)).forEach(i => { m[i.cur] = (m[i.cur] || 0) + i[k]; }); return ["USD", "KHR", "THB"].filter(c => c in m).map(c => `${c} <b>${money(m[c], c)}</b>`).join(" · "); }
function lsPaint() {
  lsRows.forEach((i, y) => { const tr = lsWs.records[y]?.[0]?.element.parentElement; if (tr) tr.classList.toggle("picked", lsPicked.has(i.no)); });
  const picked = lsRows.filter(i => lsPicked.has(i.no));
  $("lsActs").hidden = picked.length > 0; $("lsBulk").hidden = !picked.length;
  $("lsBulk").innerHTML = `已选 <b>${picked.length}</b> 张：` + P().bulk.filter(([a]) => (a !== "edit" || picked.length === 1) && (a !== "release" || picked.some(i => i.st === "open")) && (a !== "reopen" || picked.some(i => i.st === "released"))).map(([a, t, red]) => `<button class="btn link" data-ls="${a}" ${red ? 'style="color:var(--destructive)"' : ""}>${t}</button>`).join('<span class="sep">·</span>')
    + `<span class="sep">·</span><button class="btn link" style="color:var(--muted-foreground)" data-ls="unpick">取消选择</button>`;
  const lbl = { amt: "金额", gross: "含税金额", open: "未收" };
  $("g3foot").innerHTML = `<span>共 <b>${lsRows.length}</b> 张</span>` + P().sums.map(k => `<span>${lbl[k]} ${sums(lsRows, k) || "—"}</span>`).join("") + `<span class="grow"></span>`
    + (picked.length ? `<span>已选 <b>${picked.length}</b> 张：金额 ${sums(picked, "amt")}</span>` : "");
  lsFactbox(picked.length === 1 ? picked[0] : null);
}
// 信息栏：没选或选了多行收起；选中一行展开；手动开关过就记住（每张列表单独记）；列多到放不下时一定收起
const fb3Key = () => "ledgerline.factbox.销售发票";
function fb3Stored() { try { return localStorage.getItem(fb3Key()); } catch (_) { return null; } }
function lsFbFits() {
  const need = 36 + lsOrder.filter(k => !lsHidden.has(k)).reduce((s, k) => s + lcol(k).width, 0);
  return need <= $("listFrame").querySelector(".pagebody").clientWidth - 280 - 12;
}
function lsFactbox(inv) {
  const m = fb3Stored(), want = m ? m === "open" : !!inv, side = $("subnav3"); $("fb3Auto").hidden = !m;
  if (want && !lsFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; fitChips(); }
  else if (!want && side.dataset.auto) { side.classList.remove("closed"); delete side.dataset.auto; fitChips(); }
  const fits = lsFbFits();
  setFb($("fb3"), fits && (m ? m === "open" : !!inv));
  $("fb3").querySelector("[data-fbtoggle]").title = fits ? "" : "显示的列太多，放不下信息栏";
  if (!inv) { $("fb3T").textContent = "信息"; $("fb3Body").innerHTML = `<div class="fs muted">选中一张发票，看这个客户的情况</div>`; return; }
  const mine = POSTED.filter(i => i.cust === inv.cust && !dead(i) && i.open !== 0);
  $("fb3T").textContent = "客户 · " + inv.cust;
  $("fb3Body").innerHTML = `<div class="fs"><h5>余额</h5>${sums(mine, "open").split(" · ").filter(Boolean).map(s => `<div class="kv"><span class="muted">未收</span><span class="num">${s}</span></div>`).join("") || '<div class="muted">没有未收</div>'}
      ${mine.some(i => i.st === "overdue") ? `<div class="kv"><span class="muted">其中逾期</span><span class="num" style="color:var(--danger)">${sums(mine.filter(i => i.st === "overdue"), "open")}</span></div>` : ""}</div>
    <div class="fs"><h5>未收的发票</h5>${mine.length ? `<table><thead><tr><th>发票</th><th>到期</th><th class="num">未收</th></tr></thead><tbody>${mine.map(i => `<tr><td><a class="lk" href="#" data-no="${i.no}">${i.no}</a></td><td>${i.due.slice(5)}</td><td class="num">${money(i.open, i.cur)}</td></tr>`).join("")}</tbody></table>` : '<div class="muted">没有</div>'}</div>
    <div class="fs"><h5>最近收款</h5>${(PAYS[inv.cust] || []).map(([d, no, a, c]) => `<div class="kv"><span>${d.slice(5)} <a class="lk" href="#">${no}</a></span><span class="num">${money(a, c)} ${c}</span></div>`).join("") || '<div class="muted">没有</div>'}</div>`;
}
function openInv(no) { if (no) location.href = "page-document.html?no=" + encodeURIComponent(no); }
// ---- 筛选条 ----
const CHIPS = [["period", "日期"], ["cust", "客户"], ["cur", "币种"], ["st", "状态"]];
function rangeText() {   // 跨年才写年份：2025-12-20 至 01-05；同一年：10-10 至 10-31
  const f = LS.from, t = LS.to, cross = f && t && f.slice(0, 4) !== t.slice(0, 4);
  if (f && t) return cross ? `${f} 至 ${t.slice(5)}` : `${f.slice(5)} 至 ${t.slice(5)}`;
  return f ? `从 ${f.slice(5)}` : `到 ${t.slice(5)}`;
}
function chipVal(k) {
  if (k === "period") { if (LS.period === "全部") return null; const v = LS.period === "custom" ? rangeText() : LS.period; return { short: v, full: LS.period === "custom" ? `${LS.from || "…"} 至 ${LS.to || "…"}` : v }; }
  if (!LS[k].length) return null;
  const names = k === "st" ? LS[k].map(v => P().stFilter[v][0]) : LS[k];
  return { short: names.length > 1 ? `${names.length} 个` : names[0], full: names.join("、") };
}
function chipHtml(k, label) {
  const v = chipVal(k);
  return `<span class="chipwrap" data-k="${k}"><button class="chip ${v ? "set" : ""}" data-chip="${k}" ${v ? `title="${label}：${v.full}"` : ""}>`
    + (v ? `<span class="cl">${label}：</span><span class="cv">${v.short}</span><span class="x" data-unset="${k}" title="去掉">${icon("x")}</span>` : `${label}${icon("down")}`) + `</button></span>`;
}
// 放不下就不换行、不撑宽：放得下的显示，其余收进“+N 个筛选”
function fitChips() {
  const box = $("lsChips"), tools = box.parentElement, wraps = [...box.querySelectorAll(".chipwrap[data-k]")];
  box.querySelector(".chipmore")?.remove(); wraps.forEach(w => w.hidden = false);
  const others = [...tools.children].filter(c => c !== box && !c.classList.contains("grow")).reduce((s, c) => s + c.offsetWidth + 8, 0);
  const clear = box.querySelector("[data-ls='clear']"), avail = tools.clientWidth - others - (clear ? clear.offsetWidth + 4 : 0) - 8;
  const widths = wraps.map(w => w.offsetWidth + 4);
  if (widths.reduce((a, b) => a + b, 0) <= avail) return;
  let acc = 0, hid = [];
  wraps.forEach((w, i) => { if (!hid.length && acc + widths[i] <= avail - 96) acc += widths[i]; else { hid.push(w.dataset.k); w.hidden = true; } });
  const more = document.createElement("span"); more.className = "chipwrap chipmore";
  more.innerHTML = `<button class="chip set" data-more-chips="${hid.join(",")}">+${hid.length} 个筛选</button>`;
  clear ? box.insertBefore(more, clear) : box.appendChild(more);
}
// 打开的下拉：点外面 = 确定（多选的照样生效）
function applyOpenMenus() { document.querySelectorAll(".chipwrap .menu").forEach(m => { const a = m._apply; m.remove(); a && a(); }); }
function lsMenu(anchor, html, onClick) {
  document.querySelectorAll(".chipwrap .menu").forEach(m => m.remove());
  const m = document.createElement("div"); m.className = "menu"; m.innerHTML = html;
  m.addEventListener("click", e => { e.stopPropagation(); onClick(e, m); });
  anchor.parentElement.appendChild(m); return m;
}
const optHtml = items => items.map(([v, label, on]) => `<button data-v="${v}" class="${on ? "on" : ""}">${label}${icon("check", "ck")}</button>`).join("");
function lsRangeMenu(anchor) {
  const m = lsMenu(anchor, `<div class="range"><label>从</label><input class="input" id="lsFrom" value="${LS.from}" placeholder="2026-10-01"><label>到</label><input class="input" id="lsTo" value="${LS.to}" placeholder="2026-11-30">
    <div class="foot"><span role="button" tabindex="0" class="btn ghost sm" data-v="cancel">取消</span><span role="button" tabindex="0" class="btn sm" data-v="ok">确定</span></div></div>`, (e, m) => {
    const b = e.target.closest("[data-v]"); if (!b) return;
    if (b.dataset.v === "ok") { LS.from = $("lsFrom").value.trim(); LS.to = $("lsTo").value.trim(); LS.period = LS.from || LS.to ? "custom" : "全部"; }
    m.remove(); lsRender();
  });
  ["lsFrom", "lsTo"].forEach(id => jSuites.calendar($(id), { format: "YYYY-MM-DD", readonly: false, ...CAL_TEXT }));
  m.classList.add("rangemenu");
}
// 多选：客户有搜索框（和基础页“输入”选择器一样按名称包含来搜），已选的排在前面；币种、状态只有勾选
function multiMenu(anchor, k) {
  const uniq = f => [...new Set(P().rows.map(f))];
  const opts = k === "cust" ? uniq(i => i.cust).map(v => [v, v]) : k === "cur" ? uniq(i => i.cur).map(v => [v, v]) : Object.entries(P().stFilter).map(([v, [l]]) => [v, l]);
  const pend = new Set(LS[k]), sorted = [...opts.filter(o => pend.has(o[0])), ...opts.filter(o => !pend.has(o[0]))];
  const m = lsMenu(anchor, (k === "cust" ? `<div class="ps">${icon("search", "muted")}<input class="msq" placeholder="搜客户…" autocomplete="off"></div>` : "")
    + `<div class="mlist"></div><div class="mfoot"><span role="button" tabindex="0" class="btn ghost sm" data-a="clear">清除</span><span role="button" tabindex="0" class="btn sm" data-a="ok">确定</span></div>`, (e, m) => {
    const a = e.target.closest("[data-a]"); if (!a) return;
    if (a.dataset.a === "clear") pend.clear();
    m.remove(); m._apply();
  });
  m.classList.add("multi");
  const list = () => { const q = (m.querySelector(".msq")?.value || "").trim().toLowerCase(), rows = sorted.filter(([, l]) => !q || l.toLowerCase().includes(q));
    m.querySelector(".mlist").innerHTML = rows.map(([v, l]) => `<label class="opt"><input type="checkbox" class="cbox" data-v="${v}" ${pend.has(v) ? "checked" : ""}><span>${l}</span></label>`).join("") || '<div class="mnone">没有对得上的客户</div>'; };
  m._apply = () => { LS[k] = opts.map(o => o[0]).filter(v => pend.has(v)); lsRender(); };
  m.addEventListener("change", e => { const cb = e.target.closest(".cbox"); if (cb) cb.checked ? pend.add(cb.dataset.v) : pend.delete(cb.dataset.v); });
  m.addEventListener("input", e => { if (e.target.classList.contains("msq")) list(); });
  m.addEventListener("keydown", e => { if (e.key === "Enter") { e.preventDefault(); m.remove(); m._apply(); } if (e.key === "Escape") m.remove(); });
  list(); m.querySelector(".msq")?.focus();
}
function openChip(k) {
  const chip = $("lsChips").querySelector(`.chipwrap[data-k="${k}"]:not([hidden]) [data-chip]`) || $("lsChips").querySelector("[data-more-chips]");
  if (!chip) return;
  if (k !== "period") return multiMenu(chip, k);
  lsMenu(chip, optHtml([...["全部", "本月", "上月", "今年"].map(p => [p, p, LS.period === p]), ["custom", "自定义区间…", LS.period === "custom"]]), (ev, m) => {
    const b = ev.target.closest("button[data-v]"); if (!b) return;
    if (b.dataset.v === "custom") { lsRangeMenu(chip); return; }
    m.remove(); Object.assign(LS, { period: b.dataset.v, from: "", to: "" }); lsRender();
  });
}
$("lsChips").addEventListener("click", e => {
  const un = e.target.closest("[data-unset]");
  if (un) { e.stopPropagation(); applyOpenMenus(); const k = un.dataset.unset; if (k === "period") Object.assign(LS, { period: "全部", from: "", to: "" }); else LS[k] = []; lsRender(); return; }
  const mo = e.target.closest("[data-more-chips]");
  if (mo && !e.target.closest(".menu")) {
    e.stopPropagation(); applyOpenMenus();
    const btn = $("lsChips").querySelector("[data-more-chips]"), keys = btn.dataset.moreChips.split(",");
    lsMenu(btn, keys.map(k => { const v = chipVal(k), l = CHIPS.find(c => c[0] === k)[1]; return `<button data-open="${k}" title="${v ? `${l}：${v.full}` : l}">${l}${v ? `：${v.short}` : ""}</button>`; }).join(""),
      (ev) => { const b = ev.target.closest("[data-open]"); if (b) openChip(b.dataset.open); });
    return;
  }
  const c = e.target.closest("[data-chip]"); if (!c || e.target.closest(".menu")) return; e.stopPropagation();
  const k = c.dataset.chip; applyOpenMenus(); openChip(k);
});
document.addEventListener("click", e => { if (!e.target.closest(".chipwrap, .jcalendar")) applyOpenMenus(); });
$("lsSide").addEventListener("click", e => { const b = e.target.closest("[data-side]"); if (b && b.dataset.side !== lsPage) lsOpenPage(b.dataset.side); });
$("lsQ").addEventListener("input", e => { LS.q = e.target.value; lsRender(); });
$("listFrame").addEventListener("click", e => {
  const a = e.target.closest("a[data-no]"); if (a) { e.preventDefault(); openInv(a.dataset.no); return; }
  const b = e.target.closest("[data-ls]"); if (!b) return;
  const act = b.dataset.ls, n = lsPicked.size;
  if (act === "clear") { Object.assign(LS, { q: "", period: "全部", from: "", to: "", cust: [], cur: [], st: [] }); $("lsQ").value = ""; lsRender(); }
  else if (act === "unpick") { lsPicked.clear(); lsWs.resetSelection(); lsPaint(); }
  else if (act === "new") location.href = "page-document.html?new=1";
  else if (act === "edit" || act === "delete") lsEditDelete(act);
  else if (act === "release" || act === "reopen") lsRelease(act);
  else toast(`${ACT_TEXT[act] || act}${n ? `：选中的 ${n} 张` : ""}（样张不做事）`);
});
// 点列头排序（拖动、拉宽不算）；点行号选中（Shift 连选、Ctrl 加选）
let lsDown = null;
$("g3").addEventListener("mousedown", e => {
  const h = e.target.closest("thead td[data-x]");
  if (h) { const r = h.getBoundingClientRect(); lsDown = { x: e.clientX, y: e.clientY, edge: r.right - e.clientX < 8 }; return; }
  const rn = e.target.closest("tbody td:first-child"); if (!rn) return;
  e.preventDefault(); e.stopPropagation();
  const y = +rn.parentElement.dataset.y, no = lsRows[y]?.no; if (!no) return;
  if (e.ctrlKey || e.metaKey) { lsPicked.has(no) ? lsPicked.delete(no) : lsPicked.add(no); lsAnchor = no; }
  else if (e.shiftKey && lsAnchor) { const a = lsRows.findIndex(i => i.no === lsAnchor); lsPicked = new Set(lsRows.slice(Math.min(a, y), Math.max(a, y) + 1).map(i => i.no)); }
  else { lsPicked = new Set([no]); lsAnchor = no; }
  lsFromRowNum = true; try { lsWs.resetSelection(); } finally { lsFromRowNum = false; }
  lsPaint();
}, true);
$("g3").addEventListener("click", e => {
  const h = e.target.closest("thead td[data-x]"); if (!h || !lsDown) return;
  const moved = Math.abs(e.clientX - lsDown.x) + Math.abs(e.clientY - lsDown.y) > 4, edge = lsDown.edge; lsDown = null;
  if (moved || edge) return;
  const k = lsOrder[+h.dataset.x]; LS.sortDir = LS.sortK === k ? -LS.sortDir : 1; LS.sortK = k;
  lsWs.resetSelection(); lsRender();
});
// 列设置（照 Core 的 ColumnsMenu）：左边勾选；显示中按表格顺序，右边 ⋮⋮ 拖动换顺序（SortableJS）；未显示在下面
let lsColQ = "", lsSortable = null;
function lsColMenu() {
  const q = lsColQ.trim().toLowerCase(), cols = P().cols, match = c => !q || c.title.toLowerCase().includes(q);
  const row = (c, drag) => `<li data-k="${c.k}"><input type="checkbox" class="cbox" id="cm-${c.k}" ${lsHidden.has(c.k) ? "" : "checked"} ${c.lock ? 'disabled title="这一列不能隐藏"' : ""}>`
    + `<label for="cm-${c.k}">${c.title}</label>${c.lock ? icon("lock", "lock") : ""}${drag ? `<span class="grip" title="拖动换顺序">${icon("grip")}</span>` : ""}</li>`;
  const shown = lsOrder.filter(k => !lsHidden.has(k)).map(lcol), hidden = cols.filter(c => lsHidden.has(c.k));
  $("lsColMenu").innerHTML = (cols.length > 8 ? `<div class="cm-search"><input class="input" id="cmQ" placeholder="找列…" value="${lsColQ}"></div>` : "")
    + `<div class="cm-h">显示中</div><ul id="cmShown">${shown.filter(match).map(c => row(c, !q)).join("") || '<li class="cm-none">没有</li>'}</ul>`
    + `<div class="cm-h">未显示</div><ul id="cmHidden">${hidden.filter(match).map(c => row(c, false)).join("") || '<div class="cm-none">没有</div>'}</ul>`
    + `<div class="cm-foot"><button data-col="reset">恢复默认</button><span>已显示 ${shown.length} / ${cols.length} 列</span></div>`;
  lsSortable?.destroy(); lsSortable = null;
  if (!q && window.Sortable) lsSortable = Sortable.create($("cmShown"), { handle: ".grip", animation: 120, ghostClass: "ghost",
    onEnd: () => { const keys = [...$("cmShown").children].map(li => li.dataset.k); lsOrder = [...keys, ...lsOrder.filter(k => lsHidden.has(k))]; lsBuild(); lsColMenu(); } });
}
function lsColMenuRefresh() { if (!$("lsColMenu").hidden) lsColMenu(); }
$("lsColBtn").addEventListener("click", e => { e.stopPropagation(); lsColQ = ""; lsColMenu(); $("lsColMenu").hidden = !$("lsColMenu").hidden; if (!$("lsColMenu").hidden) $("cmQ")?.focus(); });
$("lsColMenu").addEventListener("click", e => {
  e.stopPropagation();
  if (e.target.closest("[data-col='reset']")) { lsOrder = P().cols.map(c => c.k); lsHidden = new Set(P().cols.filter(c => c.hide).map(c => c.k)); lsBuild(); lsColMenu(); }
});
$("lsColMenu").addEventListener("change", e => {
  const cb = e.target.closest(".cbox"); if (!cb) return; const k = cb.closest("li").dataset.k;
  if (lcol(k).lock) return;
  cb.checked ? lsHidden.delete(k) : lsHidden.add(k); lsRender(); lsColMenu();
});
$("lsColMenu").addEventListener("input", e => { if (e.target.id === "cmQ") { lsColQ = e.target.value; const pos = e.target.selectionStart; lsColMenu(); $("cmQ").focus(); $("cmQ").setSelectionRange(pos, pos); } });
$("fb3").querySelector("[data-fbtoggle]").addEventListener("click", () => {
  const side = $("subnav3");
  if (!$("fb3").classList.contains("closed") && !lsFbFits() && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.auto = "1"; fitChips(); }
  if (!lsFbFits()) { setFb($("fb3"), false); toast("显示的列太多，放不下信息栏：先在列设置里隐藏几列", true); return; }
  try { localStorage.setItem(fb3Key(), $("fb3").classList.contains("closed") ? "closed" : "open"); } catch (_) {} $("fb3Auto").hidden = false;
});
$("fb3Auto").onclick = () => { try { localStorage.removeItem(fb3Key()); } catch (_) {} lsPaint(); };
document.querySelectorAll("[data-subtoggle]").forEach(b => b.onclick = () => { const sn = b.closest(".subnav"); sn.classList.toggle("closed"); delete sn.dataset.auto; if (lsWs) { lsPaint(); fitChips(); } });
// 发布 / 取消发布（BC Release / Reopen）：不弹确认，直接改状态
function lsRelease(act) {
  const from = act === "release" ? "open" : "released", to = act === "release" ? "released" : "open";
  const picked = lsRows.filter(i => lsPicked.has(i.no)), hit = picked.filter(i => i.st === from);
  if (!picked.length) { toast("先选中一张发票", true); return; }
  if (!hit.length) { toast(act === "release" ? "选中的发票不是“未发布”" : "选中的发票不是“已发布”", true); return; }
  hit.forEach(i => i.st = to); lsRender(); toast(act === "release" ? "已发布" : "已取消发布");
}
// 更多：页头右边的 ⋯
$("lsActs").addEventListener("click", e => { const b = e.target.closest("[data-more-acts]"); if (!b) return; e.stopPropagation(); const m = b.nextElementSibling; m.hidden = !m.hidden; });
// ---- 修改 / 删除：用户看到的就是普通的改和删，不讲后台怎么记账 ----
// 后台（给我们看）：已过账的修改 = BC 更正（贷项通知单冲销 + 新发票），删除 = BC 取消（贷项通知单抵消、原发票标“已取消”）
let memoSeq = 3, psiSeq = 121;
const nextMemo = () => `SCM-${String(memoSeq++).padStart(3, "0")}`;
function lsDialog(title, buttons) {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog" role="alertdialog" aria-modal="true" style="max-width:360px"><div><h4>${title}</h4></div>
    <div class="foot">${buttons.map(([k, t, cls]) => `<button class="btn ${cls || "outline"}" data-dlg="${k}">${t}</button>`).join("")}</div></div>`;
  ov.hidden = false; ov.querySelector('[data-dlg="ok"]')?.focus();
  return new Promise(res => { ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (b || e.target === ov) { ov.hidden = true; res(b ? b.dataset.dlg : "cancel"); } }; });
}
// BC 不让改 / 删的两种情况：一句话 + 一个按钮，不解释
const LOCKED_UNTIL = "2026-10-31";   // 样张假设：10 月及以前已结账
const blockOf = (i, verb) => i.gross - i.open > 0 ? [`这张发票已收款，先撤销收款再${verb}`, "unapply", "撤销收款"]
  : i.date <= LOCKED_UNTIL ? ["这个月已结账，请开贷项通知单调整", "credit", "开贷项通知单"] : null;
function lsNotice(no, [line, act, label]) {
  const ov = $("lsDlg");
  ov.innerHTML = `<div class="dialog notice" role="dialog" aria-modal="true" style="max-width:380px"><p>${icon("alert")}<span><b>${no}</b>：${line}</span></p>
    <div class="foot"><button class="btn ghost" data-dlg="cancel">知道了</button><button class="btn" data-dlg="${act}">${label}</button></div></div>`;
  ov.hidden = false;
  ov.onclick = e => { const b = e.target.closest("[data-dlg]"); if (!b && e.target !== ov) return; ov.hidden = true;
    if (b && b.dataset.dlg !== "cancel") toast(`${b.dataset.dlg === "unapply" ? "打开 " + no + " 的收款核销" : "新建贷项通知单，冲 " + no}（样张不做事）`); };
}
function toastHtml(html) { toast(""); $("toastText").innerHTML = html; }
$("toast").addEventListener("click", e => { const a = e.target.closest("[data-no]"); if (a) { e.preventDefault(); openInv(a.dataset.no); } });
async function lsEditDelete(act) {
  const picked = lsRows.filter(i => lsPicked.has(i.no) && !dead(i));
  if (!picked.length) { toast("先选中一张发票", true); return; }
  if (lsPage === "posted") { const bad = picked.find(i => blockOf(i, "")); if (bad) { lsNotice(bad.no, blockOf(bad, act === "edit" ? "改" : "删")); return; } }
  if (act === "edit") { location.href = `page-document.html?no=${encodeURIComponent(picked[0].no)}${lsPage === "posted" ? "&edit=1" : ""}`; return; }
  const r = await lsDialog(picked.length > 1 ? `删除 ${picked.length} 张发票？` : `删除 ${picked[0].no}？`, [["cancel", "取消"], ["ok", "删除", "danger"]]);
  if (r !== "ok") return;
  if (lsPage === "draft") picked.forEach(i => DRAFTS.splice(DRAFTS.indexOf(i), 1));
  else picked.forEach(i => Object.assign(i, { st: "cancelled", open: 0, memoNo: nextMemo() }));
  lsPicked.clear(); lsRender(); toast(picked.length > 1 ? `已删除 ${picked.length} 张` : "已删除");
}
// 模拟“修改后保存”：只改 BC 1355 那组字段（到期日、承诺付款日、争议状态、备注、您的参考号、付款方式…）只说“已保存”；
// 改了别的（外部单据编号、金额…），后台一次做完 取消 + 新发票 + 过账，就说“已保存为 PSI-0121”
function lsSimSave(no, kind) {
  if (lsPage !== "posted") lsOpenPage("posted");
  const i = POSTED.find(x => x.no === no); if (!i || dead(i)) { toast(`${no} 已经删除或改过了`, true); return; }
  const bad = blockOf(i, "改"); if (bad) { lsNotice(no, bad); return; }
  if (kind === "fields") { toast("已保存"); return; }
  const n = `PSI-0${psiSeq++}`;
  POSTED.push({ ...i, no: n, date: TODAY, open: i.gross, st: i.due < TODAY ? "overdue" : "unpaid", memoNo: undefined, newNo: undefined });
  Object.assign(i, { st: "corrected", open: 0, memoNo: nextMemo(), newNo: n });
  lsPicked = new Set([n]); lsRender(); toastHtml(`已保存为 <a class="lk" href="#" data-no="${n}">${n}</a>`);
}
document.querySelectorAll("[data-try]").forEach(b => b.onclick = () => {
  if (b.dataset.act === "save") { lsSimSave(b.dataset.try, b.dataset.kind); return; }
  if (lsPage !== "posted") lsOpenPage("posted");
  lsPicked = new Set([b.dataset.try]); lsPaint(); lsEditDelete(b.dataset.act);
});
// 点空白处（不在行上）或按 Esc：取消选中，信息栏收起（同日记账页）
function lsClear() { if (!lsPicked.size) return; lsPicked.clear(); try { lsWs.resetSelection(); } catch (_) {} lsPaint(); }
$("listFrame").addEventListener("mousedown", e => {
  if (e.target.closest("#g3 tbody, #g3 thead, #fb3, .menu, .chipwrap, .page-head, .ltools, .qv, .subnav, .app-bar, .gridfoot, .jcalendar, .jcontextmenu")) return;
  lsClear();
});
document.addEventListener("keydown", e => { if (e.key === "Escape" && lsPicked.size && (jspreadsheet.current === lsWs || !jspreadsheet.current) && !document.querySelector(".chipwrap .menu")) lsClear(); });
addEventListener("resize", () => { if (lsWs) { lsPaint(); fitChips(); } });
lsOpenPage((() => { try { const v = localStorage.getItem(SIDE_KEY); return v in PAGES ? v : "draft"; } catch (_) { return "draft"; } })());

paintIcons();

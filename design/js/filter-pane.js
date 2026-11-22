// 筛选窗格（照 BC 的 Filter pane）：视图、筛选列表依据、筛选总计依据；筛选表达式用 BC 的写法。
// 自成一块：只通过 FP.init(host) 接到清单引擎（js/list.js），以后可以拿去别的清单用。host 提供：
//   fields()  全部字段 [{k, title, num, date}]（含清单里没显示的）     rows()  当前这一边的行（用来猜日期字段、列出状态选项）
//   chips     快速筛选 [[k, 标签]]；get(k) / set(k, v) 读写快速筛选（多选值数组；"period" 是 {from, to}；"st" 是状态数组）
//   st()      状态选项 {值: [标签]}       flow      筛选总计依据（BC 的 FlowFilter）{ fields: [[k, 标签, 类型]], apply(preds) }，可无
//   refresh() 重新筛选、重画           key       这张清单的名字（视图按它存）      frame / tools / body / gridEl  页面上的位置
const FP = (() => {
  let H = null, open = false, ex = {}, err = {}, tot = {}, totErr = {}, shown = [], view = "全部", naming = null, menuFor = null;
  const TODAY_ = typeof TODAY !== "undefined" ? TODAY : new Date().toISOString().slice(0, 10), YEAR = TODAY_.slice(0, 4);
  const esc = s => String(s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/"/g, "&quot;");
  const FUNNEL = `<svg class="i" viewBox="0 0 24 24" aria-hidden="true"><path d="M3 5h18l-7 8v6l-4-2v-4z"/></svg>`;
  const SAVE = `<svg class="i" viewBox="0 0 24 24" aria-hidden="true"><path d="M5 3h11l3 3v15H5zM8 3v6h7V3M8 21v-7h8v7"/></svg>`;
  // ---------- BC 筛选表达式 ----------
  const pad = n => String(n).padStart(2, "0");
  const lastDay = (y, m) => new Date(y, m, 0).getDate();
  // 日期：2026-11-04、20261104、261104、1104（月日）、04（日）、t / today / 今天、w / work（工作日期）、p1–p12（会计期间 = 月份）
  function parseDate(s) {
    s = s.trim().toLowerCase(); const ty = TODAY_;
    if (/^(t|to|tod|toda|today|今天)$/.test(s) || /^(w|wo|wor|work|workdate|工作日期)$/.test(s)) return [ty, ty];
    let m = s.match(/^(?:p|period)(\d{0,2})$/); if (m) { const n = +(m[1] || 1); if (n < 1 || n > 12) return null; return [`${YEAR}-${pad(n)}-01`, `${YEAR}-${pad(n)}-${lastDay(+YEAR, n)}`]; }
    if ((m = s.match(/^(\d{4})[-/. ](\d{1,2})[-/. ](\d{1,2})$/))) return ok(+m[1], +m[2], +m[3]);
    if (/^\d{8}$/.test(s)) return ok(+s.slice(0, 4), +s.slice(4, 6), +s.slice(6));
    if (/^\d{6}$/.test(s)) return ok(2000 + +s.slice(0, 2), +s.slice(2, 4), +s.slice(4));
    if (/^\d{4}$/.test(s)) return ok(+YEAR, +s.slice(0, 2), +s.slice(2));
    if (/^\d{1,2}$/.test(s)) return ok(+YEAR, +ty.slice(5, 7), +s);
    return null;
    function ok(y, mo, d) { if (mo < 1 || mo > 12 || d < 1 || d > lastDay(y, mo)) return null; const v = `${y}-${pad(mo)}-${pad(d)}`; return [v, v]; }
  }
  const parseNum_ = s => { const t = s.trim().replace(/,/g, ""); return /^-?\d+(\.\d+)?$/.test(t) ? +t : null; };
  // 把表达式拆成：| 之间是“或”，& 之间是“且”；单引号里的符号不算
  function split(s, ch) { const out = []; let cur = "", q = false; for (const c of s) { if (c === "'") q = !q; if (c === ch && !q) { out.push(cur); cur = ""; } else cur += c; } out.push(cur); return q ? null : out; }
  // 文本：默认完全一致（分大小写）；* 任意多个字符，? 一个字符，@ 不分大小写，'…' 原样，'' = 空
  function textTest(raw) {
    let s = raw.trim(), ci = false;
    if (s.startsWith("@")) { ci = true; s = s.slice(1); }
    if (s === "''") return v => (v ?? "") === "";
    if (/^'.*'$/.test(s)) { const lit = s.slice(1, -1); return v => ci ? String(v ?? "").toLowerCase() === lit.toLowerCase() : String(v ?? "") === lit; }
    const re = new RegExp("^" + s.replace(/[.+^${}()[\]\\]/g, "\\$&").replace(/\*/g, ".*").replace(/\?/g, ".") + "$", ci ? "i" : "");
    return v => re.test(String(v ?? ""));
  }
  // 一个条件（没有 | 和 &）→ 判断函数；出错抛中文说明。type: num | date | text
  function atom(a, type) {
    const s = a.trim(); if (!s) throw "条件是空的";
    const val = (x, end) => { if (type === "num") { const n = parseNum_(x); if (n === null) throw `“${x}”不是数字`; return n; }
      if (type === "date") { const d = parseDate(x); if (!d) throw `“${x}”不是日期（可以写 2026-11-04、1104、t、p11）`; return end ? d[1] : d[0]; } return x.replace(/^'(.*)'$/, "$1"); };
    const cmp = (v, op, b) => { if (v === "" || v === null || v === undefined) return false; const x = type === "num" ? +v : String(v); return op === ">" ? x > b : op === ">=" ? x >= b : op === "<" ? x < b : x <= b; };
    let m;
    if ((m = s.match(/^<>(.*)$/))) { const inner = m[1].trim(); if (type === "text") { const t = textTest(inner || "''"); return v => !t(v); } const b = val(inner); if (type === "date") { const d = parseDate(inner); return v => !(v >= d[0] && v <= d[1]); } return v => +v !== b; }
    if ((m = s.match(/^(>=|<=|>|<)(.+)$/))) { const op = m[1], b = val(m[2].trim(), op === ">" || op === "<="); return v => cmp(v, op, b); }
    if (s.includes("..")) { const [x, y] = s.split(".."); const lo = x.trim() ? val(x.trim(), false) : null, hi = y.trim() ? val(y.trim(), true) : null;
      if (lo === null && hi === null) throw "区间两边至少写一边，例如 ..100 或 100.."; return v => (lo === null || cmp(v, ">=", lo)) && (hi === null || cmp(v, "<=", hi)); }
    if (type === "num") { const b = val(s); return v => v !== "" && +v === b; }
    if (type === "date") { const d = parseDate(s); if (!d) throw `“${s}”不是日期（可以写 2026-11-04、1104、t、p11）`; return v => !!v && v >= d[0] && v <= d[1]; }
    return textTest(s);
  }
  // 整个表达式 → 判断函数（带上限 hi：BC 的 UPPERLIMIT，给“到期余额”用）
  function compile(expr, type) {
    const s = String(expr ?? "").trim(); if (!s) return null;
    const ors = split(s, "|"); if (!ors) throw "单引号不成对";
    const fns = ors.map(o => { const ands = split(o, "&"); if (!ands) throw "单引号不成对"; const fs = ands.map(a => atom(a, type)); return v => fs.every(f => f(v)); });
    const f = v => fns.some(g => g(v));
    if (type === "date") { const his = ors.map(o => { const t = o.trim(), r = t.includes("..") ? t.split("..")[1].trim() : t.replace(/^<=?/, ""); const d = r && parseDate(r); return d ? d[1] : null; }); f.hi = his.every(Boolean) ? his.sort().pop() : null; }
    return f;
  }
  // ---------- 字段 ----------
  const fields = () => H.fields();
  const fld = k => fields().find(f => f.k === k) || (H.flow?.fields || []).map(([k2, t, ty]) => ({ k: k2, title: t, [ty]: true })).find(f => f.k === k);
  const typeOf = f => f.num ? "num" : f.date ? "date" : (() => { const v = H.rows().find(r => r[f.k])?.[f.k]; return /^\d{4}-\d{2}-\d{2}$/.test(v || "") ? "date" : "text"; })();
  const chipK = k => H.chips.some(c => c[0] === k && k !== "period");
  const DATE_K = "date";   // 快速筛选“日期”对应的字段
  const SPECIAL = /[&|()=]|\.\./;
  const quote = v => SPECIAL.test(v) ? `'${v}'` : v;
  // 一个字段现在的表达式（快速筛选和窗格是同一份状态）
  function exprOf(k) {
    if (k in ex) return ex[k];
    if (k === DATE_K && H.chips.some(c => c[0] === "period")) { const p = H.get("period"); return p ? `${p.from}..${p.to}` : ""; }
    if (chipK(k)) return (H.get(k) || []).map(quote).join("|");
    return "";
  }
  const active = () => [...new Set([...shown, ...Object.keys(ex), ...H.chips.filter(([k]) => k === "st" ? H.get("st").length : k === "period" ? H.get("period") : (H.get(k) || []).length).map(([k]) => k === "period" ? DATE_K : k)])];
  // 写回：能用快速筛选表示的（简单的“或”列表、日期区间）就写进快速筛选，其余留在窗格
  function commit(k, text) {
    const s = text.trim(), f = fld(k); delete err[k];
    if (s) { try { compile(s, typeOf(f)); } catch (m) { err[k] = { text: s, msg: m }; H.refresh(); return; } }
    if (k === DATE_K && H.chips.some(c => c[0] === "period")) {
      const m = s.match(/^([^.|&<>]*)\.\.([^.|&<>]*)$/), a = m && parseDate(m[1] || "2000-01-01"), b = m && parseDate(m[2] || "2999-12-31");
      if (!s) { delete ex[k]; H.set("period", null); } else if (m && a && b) { delete ex[k]; H.set("period", { from: m[1] ? a[0] : "", to: m[2] ? b[1] : "" }); } else { H.set("period", null); ex[k] = s; }
    } else if (chipK(k)) {
      const ors = s ? split(s, "|") : [], plain = ors && ors.every(o => o.trim() && !/[*?@<>&]|\.\.|^''$/.test(o.trim()));
      if (!s) { delete ex[k]; H.set(k, []); } else if (plain) { delete ex[k]; H.set(k, ors.map(o => o.trim().replace(/^'(.*)'$/, "$1"))); } else { H.set(k, []); ex[k] = s; }
    } else { if (s) ex[k] = s; else delete ex[k]; }
    H.refresh();
  }
  // 筛选总计依据（FlowFilter）：不减少行，只改计算出来的数（例如客户的销售额、付款）
  function applyFlow() {
    if (!H.flow) return; const preds = {};
    H.flow.fields.forEach(([k, , ty]) => { delete totErr[k]; if (!tot[k]) return; try { preds[k] = compile(tot[k], ty); } catch (m) { totErr[k] = m; } });
    H.flow.apply(preds);
  }
  // ---------- 视图（存在这台电脑的浏览器里）----------
  const VKEY = () => "ledgerline.views." + H.key;
  const loadViews = () => { try { return JSON.parse(localStorage.getItem(VKEY()) || "[]"); } catch (_) { return []; } };
  const saveViews = vs => { try { localStorage.setItem(VKEY(), JSON.stringify(vs)); } catch (_) { toast("浏览器不让存，视图只在这次打开时有效", true); } };
  const snap = () => ({ chips: Object.fromEntries(H.chips.map(([k]) => [k, H.get(k)])), ex: { ...ex }, tot: { ...tot } });
  function restore(s) {
    ex = { ...(s?.ex || {}) }; tot = { ...(s?.tot || {}) }; err = {}; shown = [];
    H.chips.forEach(([k]) => H.set(k, s?.chips?.[k] ?? (k === "period" ? null : [])));
    applyFlow(); H.refresh();
  }
  // ---------- 画 ----------
  const anyFilter = () => active().some(k => exprOf(k) || (k === "st" && H.get("st").length)) || Object.values(tot).some(Boolean);
  function rowHtml(k) {
    const f = fld(k); if (!f) return "";
    if (k === "st") { const st = H.st(), on = H.get("st"); return `<div class="fprow" data-k="st"><div class="fpl"><span>${f.title || "状态"}</span><button class="fpx" data-fpdel="st" title="去掉">×</button></div>
      <div class="fpopts">${Object.entries(st).map(([v, [l]]) => `<label><input type="checkbox" data-fpst="${v}" ${on.includes(v) ? "checked" : ""}>${l}</label>`).join("")}</div></div>`; }
    const e = err[k], v = e ? e.text : exprOf(k);
    return `<div class="fprow" data-k="${k}"><div class="fpl"><span>${esc(f.title)}</span><button class="fpx" data-fpdel="${k}" title="去掉这个筛选">×</button></div>
      <input class="input fpin ${e ? "bad" : ""}" data-fpk="${k}" value="${esc(v)}" placeholder="${typeOf(f) === "num" ? "例：>1000 或 100..500" : typeOf(f) === "date" ? "例：2026-11-01..2026-11-30 或 p11" : "例：@*mart* 或 A|B"}" autocomplete="off" spellcheck="false">
      ${e ? `<div class="fperr">${esc(e.msg)}</div>` : ""}</div>`;
  }
  function totRowHtml([k, title, ty]) {
    if (!(k in tot)) return "";
    return `<div class="fprow" data-k="${k}"><div class="fpl"><span>${title}</span><button class="fpx" data-fptdel="${k}" title="去掉">×</button></div>
      <input class="input fpin ${totErr[k] ? "bad" : ""}" data-fptk="${k}" value="${esc(tot[k])}" placeholder="${ty === "date" ? "例：2026-11-01..2026-11-30" : "例：工程部"}" autocomplete="off" spellcheck="false">${totErr[k] ? `<div class="fperr">${esc(totErr[k])}</div>` : ""}</div>`;
  }
  function paneHtml() {
    const vs = loadViews();
    const vRow = (name, i) => naming && naming.i === i ? `<div class="fpv"><input class="input fpname" value="${esc(naming.name)}" data-fpname="${i}"></div>`
      : `<div class="fpv ${view === name ? "on" : ""}"><button class="fpvn" data-fpview="${i}">${esc(name)}</button>${i >= 0 ? `<button class="fpx" data-fpvmore="${i}" title="更多">⋯</button>` : ""}
        ${menuFor === i ? `<div class="menu fpvmenu"><button data-fprename="${i}">重命名</button><button data-fpremove="${i}" class="dangerous">删除</button></div>` : ""}</div>`;
    return `<div class="fph"><b>筛选</b><span class="grow"></span><button class="btn ghost icon sm" data-fpsave title="保存视图">${SAVE}</button><button class="btn ghost icon sm" data-fptoggle title="隐藏筛选窗格（Shift+F3）">${icon("x")}</button></div>
      <div class="fpsec"><h6>视图</h6>${vRow("全部", -1)}${vs.map((v, i) => vRow(v.name, i)).join("")}${naming && naming.i === vs.length ? vRow("", vs.length) : ""}</div>
      <div class="fpsec"><h6>筛选列表依据</h6>${active().map(rowHtml).join("")}<div class="fpadd"><button class="btn link xs" data-fpadd="list">+ 筛选</button></div></div>
      ${H.flow ? `<div class="fpsec"><h6>筛选总计依据</h6>${H.flow.fields.map(totRowHtml).join("")}<div class="fpadd"><button class="btn link xs" data-fpadd="tot">+ 筛选</button></div></div>` : ""}
      <div class="fpfoot"><button class="btn outline sm" data-fpclear ${anyFilter() ? "" : "disabled"}>清除筛选</button></div>`;
  }
  function barHtml() {
    const parts = active().map(k => { const f = fld(k); if (!f) return ""; if (k === "st") { const on = H.get("st"); return on.length ? [k, f.title || "状态", on.map(v => H.st()[v][0]).join("|")] : ""; } const v = exprOf(k); return v ? [k, f.title, v] : ""; }).filter(Boolean);
    const tparts = H.flow ? H.flow.fields.filter(([k]) => tot[k]).map(([k, t]) => [k, t, tot[k], true]) : [];
    if (!parts.length && !tparts.length) return "";
    return `<span class="muted">已筛选：</span>` + [...parts, ...tparts].map(([k, t, v, isTot]) => `<span class="fpchip" title="${esc(t)} ${esc(v)}${isTot ? "（筛选总计依据）" : ""}">${esc(t)} <b>${esc(v)}</b>${isTot ? '<small>总计</small>' : ""}<button class="fpx" ${isTot ? `data-fptdel="${k}"` : `data-fpdel="${k}"`} title="去掉">×</button></span>`).join('<span class="sep">·</span>')
      + `<button class="btn link xs" data-fpclear>清除筛选</button>`;
  }
  function paint() {
    if (!H) return;
    H.frame.classList.toggle("fp-open", open);
    pane.hidden = !open; if (open && !pane.contains(document.activeElement)) { pane.innerHTML = paneHtml(); paintIcons(pane); }
    bar.innerHTML = barHtml(); bar.hidden = !bar.innerHTML;
    btn.classList.toggle("on", open); btn.classList.toggle("has", anyFilter());
  }
  function toggle(v = !open) {
    open = v; const side = H.frame.querySelector(".subnav");
    if (open && side && !side.classList.contains("closed")) { side.classList.add("closed"); side.dataset.fpauto = "1"; }   // 腾地方：先收起左边页面栏
    if (!open && side?.dataset.fpauto) { side.classList.remove("closed"); delete side.dataset.fpauto; }
    pane.innerHTML = paneHtml(); paintIcons(pane); H.refresh();
  }
  // ---------- 加字段的选择框：任何字段都能加（包括清单里没显示的）----------
  function pickField(anchor, list, onPick) {
    pane.querySelector(".fppick")?.remove();
    const m = document.createElement("div"); m.className = "menu fppick";
    m.innerHTML = `<div class="ps">${icon("search", "muted")}<input class="msq" placeholder="字段名…" autocomplete="off"></div><div class="mlist"></div>`;
    const draw = () => { const q = m.querySelector(".msq").value.trim().toLowerCase(); m.querySelector(".mlist").innerHTML = list.filter(f => !q || f.title.toLowerCase().includes(q)).map(f => `<button data-pick="${f.k}">${esc(f.title)}</button>`).join("") || '<div class="mnone">没有这个字段</div>'; };
    m.addEventListener("input", draw); m.addEventListener("click", e => { e.stopPropagation(); const b = e.target.closest("[data-pick]"); if (b) { m.remove(); onPick(b.dataset.pick); } });
    anchor.parentElement.appendChild(m); draw(); m.querySelector(".msq").focus();
  }
  // ---------- 事件 ----------
  let pane, bar, btn;
  function wire() {
    pane.addEventListener("click", e => {
      const t = e.target;
      if (t.closest("[data-fptoggle]")) return toggle(false);
      if (t.closest("[data-fpclear]")) { view = "全部"; restore(null); return; }
      const del = t.closest("[data-fpdel]"); if (del) { const k = del.dataset.fpdel; shown = shown.filter(x => x !== k); delete err[k]; if (k === "st") { H.set("st", []); H.refresh(); } else commit(k, ""); return; }
      const tdel = t.closest("[data-fptdel]"); if (tdel) { delete tot[tdel.dataset.fptdel]; applyFlow(); H.refresh(); return; }
      const add = t.closest("[data-fpadd]"); if (add) { e.stopPropagation();
        if (add.dataset.fpadd === "tot") pickField(add, H.flow.fields.filter(([k]) => !(k in tot)).map(([k, title]) => ({ k, title })), k => { tot[k] = ""; pane.innerHTML = paneHtml(); paintIcons(pane); pane.querySelector(`[data-fptk="${k}"]`)?.focus(); });
        else pickField(add, fields().filter(f => !active().includes(f.k)), k => focus(k));
        return; }
      const vw = t.closest("[data-fpview]"); if (vw) { const i = +vw.dataset.fpview, vs = loadViews(); view = i < 0 ? "全部" : vs[i].name; menuFor = null; restore(i < 0 ? null : vs[i].s); return; }
      const vm = t.closest("[data-fpvmore]"); if (vm) { e.stopPropagation(); menuFor = menuFor === +vm.dataset.fpvmore ? null : +vm.dataset.fpvmore; pane.innerHTML = paneHtml(); paintIcons(pane); return; }
      const rn = t.closest("[data-fprename]"); if (rn) { const i = +rn.dataset.fprename; menuFor = null; naming = { i, name: loadViews()[i].name }; pane.innerHTML = paneHtml(); pane.querySelector(".fpname").select(); return; }
      const rm = t.closest("[data-fpremove]"); if (rm) { const vs = loadViews(), [gone] = vs.splice(+rm.dataset.fpremove, 1); saveViews(vs); menuFor = null; if (view === gone.name) { view = "全部"; restore(null); } else { pane.innerHTML = paneHtml(); paintIcons(pane); } toast(`已删除视图“${gone.name}”`); return; }
      if (t.closest("[data-fpsave]")) {   // 当前是自己存的视图 → 更新它；是“全部” → 存成新视图，先起名（默认“全部 (副本)”）
        const vs = loadViews(), i = vs.findIndex(v => v.name === view);
        if (i >= 0) { vs[i].s = snap(); saveViews(vs); toast(`已保存视图“${view}”`); }
        else { naming = { i: vs.length, name: "全部 (副本)" }; pane.innerHTML = paneHtml(); pane.querySelector(".fpname").select(); }
      }
    });
    pane.addEventListener("change", e => {
      const st = e.target.closest("[data-fpst]"); if (st) { const on = new Set(H.get("st")); st.checked ? on.add(st.dataset.fpst) : on.delete(st.dataset.fpst); H.set("st", [...on]); H.refresh(); return; }
    });
    const commitInput = el => {
      if (el._done) return; el._done = true;
      if (el.dataset.fpk) { const k = el.dataset.fpk; if (el.value.trim() === (err[k] ? err[k].text : exprOf(k))) return; commit(k, el.value); }
      else if (el.dataset.fptk) { if (el.value.trim() === tot[el.dataset.fptk]) return; tot[el.dataset.fptk] = el.value.trim(); applyFlow(); H.refresh(); }
      else if (el.dataset.fpname !== undefined) { const i = +el.dataset.fpname, vs = loadViews(), name = el.value.trim() || "全部 (副本)";
        if (i < vs.length) { if (view === vs[i].name) view = name; vs[i].name = name; } else { vs.push({ name, s: snap() }); view = name; toast(`已保存视图“${name}”`); }
        naming = null; saveViews(vs); pane.innerHTML = paneHtml(); paintIcons(pane); }
    };
    pane.addEventListener("keydown", e => { const el = e.target.closest(".fpin, .fpname"); if (!el) return; if (e.key === "Enter") { e.preventDefault(); commitInput(el); } if (e.key === "Escape" && naming) { naming = null; pane.innerHTML = paneHtml(); paintIcons(pane); } });
    pane.addEventListener("focusout", e => { const el = e.target.closest(".fpin, .fpname"); if (el && document.contains(el)) setTimeout(() => commitInput(el), 0); });
    document.addEventListener("click", e => { if (!e.target.closest(".fppick, .fpvmenu, [data-fpadd], [data-fpvmore]")) { pane.querySelector(".fppick")?.remove(); if (menuFor !== null) { menuFor = null; pane.innerHTML = paneHtml(); paintIcons(pane); } } });
    bar.addEventListener("click", e => {
      if (e.target.closest("[data-fpclear]")) { view = "全部"; restore(null); return; }
      const d = e.target.closest("[data-fpdel]"); if (d) { const k = d.dataset.fpdel; shown = shown.filter(x => x !== k); if (k === "st") { H.set("st", []); H.refresh(); } else commit(k, ""); return; }
      const td = e.target.closest("[data-fptdel]"); if (td) { delete tot[td.dataset.fptdel]; applyFlow(); H.refresh(); }
    });
    btn.addEventListener("click", () => toggle());
    document.addEventListener("keydown", e => { if (e.shiftKey && e.key === "F3") { e.preventDefault(); toggle(); } });
  }
  // 打开窗格并把光标放在这个字段上（列菜单“筛选此列…”、“+ 筛选”）
  function focus(k, value) {
    if (!shown.includes(k)) shown.push(k);
    if (value !== undefined) { commit(k, value); }
    if (!open) toggle(true); else { pane.innerHTML = paneHtml(); paintIcons(pane); }
    const el = pane.querySelector(`[data-fpk="${k}"]`); el?.focus(); el?.select?.();
  }
  return {
    init(host) {
      H = host;
      btn = document.createElement("button"); btn.className = "btn ghost icon sm fpbtn"; btn.title = "显示 / 隐藏筛选窗格（Shift+F3）"; btn.setAttribute("aria-label", "筛选窗格"); btn.innerHTML = FUNNEL;
      H.tools.prepend(btn);
      pane = document.createElement("aside"); pane.className = "fpane"; pane.hidden = true; H.body.prepend(pane);
      bar = document.createElement("div"); bar.className = "fpbar"; bar.hidden = true; H.gridEl.before(bar);
      wire();
    },
    // 清单每一行：窗格里的表达式（快速筛选本身由清单引擎判断）
    match(i) {
      if (!H) return true;
      for (const [k, s] of Object.entries(ex)) { const f = fld(k); if (!f) continue; let fn; try { fn = compile(s, typeOf(f)); } catch (_) { continue; } if (fn && !fn(i[k])) return false; }
      return true;
    },
    // 快速筛选条上显示窗格里的高级表达式（例如“客户：@*mart*”）
    chipText(k) { const key = k === "period" ? DATE_K : k; return ex[key] ? { short: ex[key], full: ex[key] } : null; },
    clear(k) { const key = k === "period" ? DATE_K : k; delete ex[key]; delete err[key]; },
    clearAll() { ex = {}; err = {}; shown = []; },
    width: () => open ? pane.offsetWidth + 12 : 0,
    focus, paint, compile,
  };
})();

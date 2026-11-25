// 维度（BC Dimensions，Codeunit 408 DimensionManagement）：可复用组件。单据表头、单据行、日记账行都用这一份。
// - 维度弹窗 = BC 页面 480 Edit Dimension Set Entries（已过账的只读 = 页面 479 Dimension Set Entries）：dimEdit()
// - 快捷维度字段 / 行上的快捷维度列（BC Shortcut Dimension 1..8 Code，按总账设置）：dimField()、dimCols()
// - 查找维度值（BC Dimension Values，页面 537 的查找）：冻结的值灰着、不能选：dimLookup()
// - 默认维度从哪来（BC Default Dimension 352 + Default Dimension Priority 354）：dimSrcTag()；取值规则（Value Posting）：dimVpTag()
// - 检查（BC CheckDimIDComb / CheckDimValuePosting）：dimCheck()，过账时带单据和行号：dimPostErr()
// - 信息栏（BC Dimension Set Entries FactBox，页面 699）：dimFactBox()
// - 改表头维度、已经有行（BC UpdateAllLineDim）：dimConfirmLines() + dimDelta()
// 维度集 = [{ dim, val, src }]；src = { t: "vend" | "gl" | "job" | "cust" | "item" | "head", no, from } 或 null（手工填的）。
// 用之前 dimUse(配置)：{ dims: { 代码: { name, values: [[代码, 名称, { blocked }]] , blocked } }, globals: [全局 1, 全局 2], shortcuts: [8 个],
//   defaults: [{ t, no, dim, val, vp }], combos: [{ d1, d2, r: "blocked" | "limited" }], valueCombos: [{ d1, v1, d2, v2 }] }
let DIMX = { dims: {}, globals: ["", ""], shortcuts: ["", "", "", "", "", "", "", ""], defaults: [], combos: [], valueCombos: [] };
const dimUse = cfg => { DIMX = cfg; };
const dimDef = c => DIMX.dims[c];
const dimName = c => dimDef(c)?.name ?? c;
const dimValOf = (c, v) => dimDef(c)?.values.find(x => x[0] === v);
const dimValName = (c, v) => dimValOf(c, v)?.[1] ?? "";
const dimValBlocked = (c, v) => !!dimValOf(c, v)?.[2]?.blocked;
const dimGlobalNo = c => c ? DIMX.globals.indexOf(c) + 1 : 0;
const dimGet = (set, c) => set.find(e => e.dim === c);
const dimSort = set => set.slice().sort((a, b) => a.dim.localeCompare(b.dim));   // BC 按维度代码排
const dimClone = set => set.map(e => ({ ...e, src: e.src ? { ...e.src } : null }));
const dimEsc = s => String(s ?? "").replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));

// —— 小标记 ——
const DIM_SRC = { vend: ["供应商", "Vendor，表 23"], cust: ["客户", "Customer，表 18"], gl: ["科目", "G/L Account，表 15"], item: ["物品", "Item，表 27"], job: ["项目", "Job，表 167"] };
function dimSrcTag(src) {
  if (!src) return "";
  if (src.t === "head") return `<span class="dsrc" title="从表头带到这一行${src.from ? `（表头的值是${DIM_SRC[src.from.t][0]} ${src.from.no} 的默认维度）` : ""}">表头</span>`;
  const [t, en] = DIM_SRC[src.t];
  return `<span class="dsrc ${src.t}" title="默认维度：${t} ${src.no}（Default Dimension，${en}）">${t}</span>`;
}
const DIM_VP = { mandatory: ["必须填写", "Code Mandatory：这个维度必须有值"], same: ["相同代码", "Same Code：值必须和默认维度一样（默认为空时，这个维度必须为空）"], nocode: ["不允许", "No Code：这个维度必须为空"] };
const dimVpTag = r => r && r.vp ? `<span class="dvp vp-${r.vp}" title="取值规则（Value Posting = ${DIM_VP[r.vp][1]}）· 来自${DIM_SRC[r.t][0]} ${r.no}">${DIM_VP[r.vp][0]}${r.vp === "same" && r.val ? " " + r.val : ""}</span>` : "";
const dimGlobalTag = c => { const g = dimGlobalNo(c); return g ? `<span class="gtag" title="全局维度 ${g}（总账设置 Global Dimension ${g} Code）：分录上直接带这一列，可以按它筛选">全局 ${g}</span>` : ""; };
// 这一行的来源（供应商、科目、项目…）上有取值规则的默认维度
const dimRules = (sources, c) => DIMX.defaults.filter(d => d.vp && (!c || d.dim === c) && sources.some(s => s.t === d.t && (s.no === d.no || d.no === "")));

// —— 默认维度（BC GetDefaultDimID）：继承的集（表头的）+ 各来源的默认维度；priority 小的优先（BC Default Dimension Priority）
function dimDefaults(sources, inherit = [], prio = {}) {
  const set = inherit.map(e => ({ dim: e.dim, val: e.val, src: { t: "head", from: e.src && e.src.t !== "head" ? e.src : e.src?.from } }));
  sources.forEach(s => DIMX.defaults.filter(d => d.t === s.t && d.no === s.no && d.val).forEach(d => {
    const have = dimGet(set, d.dim), p = prio[s.t] ?? 99, hp = have ? (prio[have.src?.t === "head" ? "head" : have.src?.t] ?? 99) : 999;
    if (!have) set.push({ dim: d.dim, val: d.val, src: { t: s.t, no: s.no } });
    else if (p < hp) Object.assign(have, { val: d.val, src: { t: s.t, no: s.no } });
  }));
  return dimSort(set);
}
// 表头改了以后，一行的新维度集（BC GetDeltaDimSetID）：表头改了的维度改到行上；表头删了的，行上值和表头旧值一样才删
function dimDelta(line, oldH, newH) {
  let l = dimClone(line);
  oldH.forEach(o => { const n = dimGet(newH, o.dim); if ((!n || n.val !== o.val) && dimGet(l, o.dim)?.val === o.val) l = l.filter(e => e.dim !== o.dim); });
  newH.forEach(n => { const o = dimGet(oldH, n.dim); if (!o || o.val !== n.val) { l = l.filter(e => e.dim !== n.dim); l.push({ dim: n.dim, val: n.val, src: { t: "head", from: n.src } }); } });
  return dimSort(l);
}

// —— 检查（BC CheckDimValue / CheckDimIDComb / CheckDimValuePosting）。返回 [{ dim, kind: "blocked" | "comb" | "vp", text }]
function dimCheck(set, sources = []) {
  const out = [], nm = dimName;
  set.forEach(e => { if (dimDef(e.dim)?.blocked) out.push({ dim: e.dim, kind: "blocked", text: `维度 ${nm(e.dim)} 已冻结。` });
    else if (dimValBlocked(e.dim, e.val)) out.push({ dim: e.dim, kind: "blocked", text: `维度值 ${nm(e.dim)} - ${e.val} 已冻结。` }); });
  DIMX.combos.forEach(c => {
    const a = dimGet(set, c.d1), b = dimGet(set, c.d2); if (!a || !b) return;
    if (c.r === "blocked") out.push({ dim: c.d2, dims: [c.d1, c.d2], kind: "comb", text: `维度 ${nm(c.d1)} 和 ${nm(c.d2)} 不能同时使用。` });
    else if (DIMX.valueCombos.some(v => (v.d1 === c.d1 && v.v1 === a.val && v.d2 === c.d2 && v.v2 === b.val) || (v.d1 === c.d2 && v.v1 === b.val && v.d2 === c.d1 && v.v2 === a.val)))
      out.push({ dim: c.d2, dims: [c.d1, c.d2], kind: "comb", text: `维度组合 ${nm(c.d1)} - ${a.val} 和 ${nm(c.d2)} - ${b.val} 不能同时使用。` });
  });
  dimRules(sources).forEach(r => {
    const have = dimGet(set, r.dim)?.val, who = `${DIM_SRC[r.t][0]} ${r.no}`;
    if (r.vp === "mandatory" && !have) out.push({ dim: r.dim, kind: "vp", miss: true, text: `请为维度代码 ${nm(r.dim)} 选择维度值代码（${who}）。` });
    else if (r.vp === "same" && r.val && !have) out.push({ dim: r.dim, kind: "vp", miss: true, text: `需要维度代码 ${nm(r.dim)}、维度值代码 ${r.val}（${who}）。` });
    else if (r.vp === "same" && r.val && have !== r.val) out.push({ dim: r.dim, kind: "vp", text: `维度代码 ${nm(r.dim)} 的维度值代码必须是 ${r.val}（${who}），现在是 ${have}。` });
    else if ((r.vp === "nocode" || (r.vp === "same" && !r.val)) && have) out.push({ dim: r.dim, kind: "vp", text: `维度代码 ${nm(r.dim)} 的维度值代码必须为空（${who}），现在是 ${have}。` });
  });
  return out;
}
// 过账时的话（BC Purch.-Post CheckDim 的 Text：单据 + 行号 + 上面那句）
const dimPostErr = (doc, line, e) => `${doc}${line ? ` 第 ${line} 行` : ""}使用的${e.kind === "comb" ? "维度组合被冻结" : "维度无效"}：${e.text}`;

// —— 快捷维度字段（表头）和列（行）：只有总账设置里设了的快捷维度才出现（BC 没设的不显示）
function dimField(n, set, opt = {}) {
  const c = DIMX.shortcuts[n - 1]; if (!c) return "";
  const e = dimGet(set, c), bad = opt.errs?.some(x => x.dim === c || x.dims?.includes(c));
  return `<div class="dfield" title="Shortcut Dimension ${n} Code（${dimName(c)}${dimGlobalNo(c) ? "，全局维度 " + dimGlobalNo(c) : ""}）"><label>${dimName(c)}</label>`
    + `<button class="field-btn dimfld ${bad ? "missing" : ""}" data-dimfld="${n}" aria-haspopup="listbox"><span class="v" title="${e ? e.val : ""}">${e ? dimValName(c, e.val) || e.val : opt.blank ?? "—"}</span>${opt.noSrc ? "" : dimSrcTag(e?.src)}${icon("down")}</button></div>`;
}
// 行上的列：getSet(row) 给这一行的维度集，getErrs(row) 给这一行的问题；只出总账设置里设了的快捷维度
function dimCols(getSet, opt = {}) {
  return DIMX.shortcuts.map((c, k) => ({ c, n: k + 1 })).filter(x => x.c && (!opt.only || opt.only.includes(x.n))).map(({ c, n }) => ({
    t: dimName(c), en: `Shortcut Dimension ${n} Code${dimGlobalNo(c) ? `（全局维度 ${dimGlobalNo(c)}）` : ""}`, w: opt.w || 76,
    cls: (r) => { const er = opt.getErrs ? opt.getErrs(r) : []; return "dimc" + (er.some(x => x.dim === c || x.dims?.includes(c)) ? (er.find(x => x.dim === c || x.dims?.includes(c)).miss ? " miss" : " bad") : ""); },
    fmt: (r, i) => { if (!getSet(r)) return ""; const e = dimGet(getSet(r), c);
      return `<button class="dimcell" data-dimcell="${n}" data-row="${i}" title="${e ? `${e.val} ${dimValName(c, e.val)}` : "选择…"}"><span class="v">${e ? dimValName(c, e.val) || e.val : ""}</span>${e && !opt.noSrc ? dimSrcTag(e.src) : ""}</button>`; },
  }));
}

// —— 信息栏（BC Dimension Set Entries FactBox，页面 699）
function dimFactBox(set, opt = {}) {
  const errs = opt.errs || [];
  const rows = dimSort(set).map(e => { const bad = errs.some(x => x.dim === e.dim || x.dims?.includes(e.dim));
    return `<div class="kv ${bad ? "bad" : ""}"><span class="muted" title="${e.dim}">${dimName(e.dim)} ${dimGlobalTag(e.dim)}</span><span title="${e.val}">${dimValName(e.dim, e.val) || e.val} ${dimSrcTag(e.src)}</span></div>`; }).join("");
  const miss = errs.filter(x => x.miss && !dimGet(set, x.dim)).map(x => `<div class="kv bad"><span class="muted">${dimName(x.dim)}</span><span>必须填写</span></div>`).join("");
  return `<div class="fs dimfb"><h5 title="Dimension Set Entries FactBox（页面 699）">${opt.title || "维度"}${opt.edit ? `<button class="lk dimedit" data-dimedit="${opt.edit}">编辑</button>` : ""}</h5>`
    + (rows || miss ? rows + miss : `<div class="muted">没有维度</div>`)
    + (errs.length ? `<div class="dimfberr">${errs.map(x => `<div>${icon("alert")}<span>${x.text}</span></div>`).join("")}</div>` : "") + `</div>`;
}

// —— 查找维度值 / 维度：一行 = 代码、名称（全局维度带标记）；冻结的灰、划线、“已冻结”，不能选；当前值打勾
const dimLookupItems = opt => opt.dim ? dimDef(opt.dim).values.map(([c, n, x]) => ({ c, n, blk: !!x?.blocked }))
  : Object.entries(DIMX.dims).filter(([c]) => !(opt.skip || []).includes(c)).map(([c, d]) => ({ c, n: d.name, blk: !!d.blocked, g: dimGlobalNo(c) }));
const dimPoList = (s, cur, opt) => s.length ? s.map((x, i) => `<div class="po ${i === cur ? "cur" : ""} ${x.blk ? "blk" : ""} ${x.c === opt.cur ? "on" : ""}" data-i="${i}" role="option" aria-disabled="${x.blk}" title="${x.blk ? "已冻结（Blocked）：不能用在新的单据和日记账上" : ""}"><span class="code">${x.c}</span><span class="nm">${x.n}${x.g ? " " + dimGlobalTag(x.c) : ""}</span>${x.blk ? "<small>已冻结</small>" : x.c === opt.cur ? icon("check") : ""}</div>`).join("")
  : `<div class="none">没有对得上的${opt.dim ? "值" : "维度"}</div>`;
// 不弹出的样子（组件页用）
const dimLookupStatic = opt => `<div class="pop dimpop static"><div class="ps">${icon("search", "muted")}<input placeholder="${opt.dim ? `搜索${dimName(opt.dim)}的值…` : "搜索维度…"}" tabindex="-1"></div><div class="dph"><span>代码</span><span>名称</span></div><div class="pl">${dimPoList(dimLookupItems(opt), opt.hover ?? -1, opt)}</div>${opt.clear ? `<div class="pfoot"><button class="btn ghost sm" tabindex="-1">清除</button></div>` : ""}</div>`;
// —— 查找维度值 / 维度：弹出框，冻结的灰着不能选。返回 Promise：选的代码；"" = 清除；null = 没选
function dimLookup(anchor, opt) {
  let pop = document.getElementById("dimPop");
  if (!pop) { pop = document.createElement("div"); pop.id = "dimPop"; pop.className = "pop dimpop"; pop.hidden = true; document.body.appendChild(pop);
    pop.addEventListener("mousedown", e => e.stopPropagation()); }
  if (pop._done) pop._done(null);
  const items = dimLookupItems(opt);
  let cur = Math.max(0, items.findIndex(x => x.c === opt.cur));
  pop.innerHTML = `<div class="ps">${icon("search", "muted")}<input placeholder="${opt.dim ? `搜索${dimName(opt.dim)}的值…` : "搜索维度…"}" autocomplete="off"></div>
    <div class="dph"><span>代码</span><span>名称</span></div><div class="pl" role="listbox"></div>${opt.clear ? `<div class="pfoot"><button class="btn ghost sm" data-clr>清除</button></div>` : ""}`;
  const inp = pop.querySelector("input"), list = pop.querySelector(".pl");
  const shown = () => { const q = inp.value.trim().toLowerCase(); return items.filter(x => !q || (x.c + " " + x.n).toLowerCase().includes(q)); };
  const paint = () => { const s = shown(); cur = Math.min(cur, Math.max(0, s.length - 1));
    list.innerHTML = dimPoList(s, cur, opt); };
  const r = anchor.getBoundingClientRect();
  pop.style.left = Math.max(8, Math.min(r.left, innerWidth - 330)) + "px"; pop.style.top = (r.bottom + 4) + "px"; pop.hidden = false;
  paint(); if (!opt.noFocus) inp.focus();
  return new Promise(res => {
    const done = v => { pop.hidden = true; pop._done = null; document.removeEventListener("mousedown", away); res(v); };
    const away = () => done(null);
    pop._done = done;
    setTimeout(() => document.addEventListener("mousedown", away), 0);
    const pickI = i => { const x = shown()[i]; if (x && !x.blk) done(x.c); };
    list.onmousedown = e => { const o = e.target.closest(".po"); if (o) { e.preventDefault(); pickI(+o.dataset.i); } };
    const clr = pop.querySelector("[data-clr]"); if (clr) clr.onmousedown = e => { e.preventDefault(); done(""); };
    inp.oninput = () => { cur = 0; paint(); };
    inp.onkeydown = e => { e.stopPropagation(); const n = shown().length;
      if (e.key === "ArrowDown") { e.preventDefault(); cur = Math.min(n - 1, cur + 1); paint(); }
      else if (e.key === "ArrowUp") { e.preventDefault(); cur = Math.max(0, cur - 1); paint(); }
      else if (e.key === "Enter") { e.preventDefault(); pickI(cur); }
      else if (e.key === "Escape") { e.preventDefault(); done(null); } };
  });
}

// —— 维度弹窗（BC 页面 480）：opt = { title, desc, set, sources, readOnly }。确定 → Promise 给新集；取消 → null
// 维度代码、维度名称、维度值代码、维度值名称 + 来源；最后一行空行“添加维度…”；行号上点垃圾桶两次删一行（同可编辑表格的规则）
function dimEditHtml(st) {
  const errs = st.readOnly ? [] : dimCheck(st.set, st.sources);
  const rules = st.readOnly ? [] : dimRules(st.sources || []);
  const rows = st.set.map((e, i) => {
    const er = errs.filter(x => x.dim === e.dim || x.dims?.includes(e.dim)), rule = rules.find(r => r.dim === e.dim);
    return `<tr class="${er.length ? "err" : ""} ${st.armed === i ? "armed" : ""}" data-di="${i}">
      <td class="rn">${st.readOnly ? i + 1 : `<button class="dimdel" data-ddel="${i}" title="${st.armed === i ? "再点一下删除" : "删除这一行"}" aria-label="删除">${icon("trash")}</button><span>${i + 1}</span>`}</td>
      <td>${st.readOnly ? e.dim : `<button class="dimcell" data-ddim="${i}"><span class="v">${e.dim}</span>${icon("down")}</button>`} ${dimGlobalTag(e.dim)}</td>
      <td>${dimName(e.dim)}</td>
      <td class="${er.length ? (er[0].miss ? "miss" : "bad") : ""} ${!e.val ? "miss" : ""}">${st.readOnly ? e.val : `<button class="dimcell" data-dval="${i}"><span class="v ${e.val ? "" : "ph"}">${e.val || "选择…"}</span>${icon("down")}</button>`}</td>
      <td class="${dimValBlocked(e.dim, e.val) ? "muted" : ""}">${dimValName(e.dim, e.val)}</td>
      <td>${dimSrcTag(e.src)} ${dimVpTag(rule)}</td></tr>`;
  }).join("");
  const missRows = rules.filter(r => r.vp === "mandatory" || (r.vp === "same" && r.val)).filter(r => !dimGet(st.set, r.dim)).map(r =>
    `<tr class="err ghost"><td class="rn"></td><td><button class="dimcell" data-dadd="${r.dim}"><span class="v">${r.dim}</span>${icon("plus")}</button> ${dimGlobalTag(r.dim)}</td><td>${dimName(r.dim)}</td><td class="miss"><span class="muted">${r.vp === "same" ? r.val : "必须填写"}</span></td><td></td><td>${dimVpTag(r)}</td></tr>`).join("");
  const add = st.readOnly ? "" : `<tr class="blank"><td class="rn">${icon("plus", "muted")}</td><td colspan="5"><button class="dimcell add" data-dnew><span class="v ph">添加维度…</span></button></td></tr>`;
  return `<div><h4 title="${st.readOnly ? "Dimension Set Entries（页面 479）" : "Edit Dimension Set Entries（页面 480）"}">${st.title || "维度"}</h4><div class="desc">${st.desc || ""}</div></div>
    <div class="lgrid flat dimtab"><table class="lt" style="width:100%"><thead><tr><th class="rn" style="width:36px"></th>
      <th style="width:190px" title="Dimension Code">维度代码</th><th style="width:96px" title="Dimension Name">维度名称</th><th style="width:140px" title="Dimension Value Code">维度值代码</th><th title="Dimension Value Name">维度值名称</th><th style="width:170px" title="默认维度从哪来 · 取值规则（BC 页面 480 没有这一列）">来源</th></tr></thead>
      <tbody>${rows}${missRows}${add}</tbody></table></div>
    ${errs.length ? `<div class="dimerrs">${errs.map(x => `<div>${icon("alert")}<span>${x.text}</span></div>`).join("")}<p>确定可以先存，过账时会拦下。</p></div>` : ""}
    <div class="foot"><span class="xs muted dimhint">${st.readOnly ? "已过账：只能看，要改用更正（BC 页面 479）" : "全局维度 1、2 会同时写到表头 / 行的快捷维度字段上"}</span><span style="flex:1"></span>${st.readOnly ? `<button class="btn" data-cd="x">关闭</button>` : `<button class="btn outline" data-cd="cancel">取消</button><button class="btn" data-cd="ok">确定</button>`}</div>`;
}
function dimEdit(opt) {
  const st = { ...opt, set: dimSort(dimClone(opt.set || [])), armed: -1 };
  const p = fdlg(`<div class="dimbody"></div>`, 860, "dimdlg");
  const ov = $("fDlg"), body = ov.querySelector(".dimbody");
  const paint = () => { body.innerHTML = dimEditHtml(st); paintIcons(body); };
  paint();
  body.onclick = async e => {
    const b = e.target.closest("button"); if (!b || b.dataset.cd) return;
    if (b.dataset.ddel != null) { const i = +b.dataset.ddel; if (st.armed === i) { st.set.splice(i, 1); st.armed = -1; } else st.armed = i; paint(); return; }
    st.armed = -1;
    if (b.dataset.dval != null) { const e1 = st.set[+b.dataset.dval]; const v = await dimLookup(b, { dim: e1.dim, cur: e1.val });
      if (v) { e1.val = v; e1.src = null; } paint(); return; }
    if (b.dataset.ddim != null) { const e1 = st.set[+b.dataset.ddim]; const c = await dimLookup(b, { skip: st.set.map(x => x.dim).filter(x => x !== e1.dim), cur: e1.dim });
      if (c && c !== e1.dim) { e1.dim = c; e1.val = ""; e1.src = null; } paint(); return; }
    if (b.dataset.dnew != null || b.dataset.dadd != null) {
      const c = b.dataset.dadd || await dimLookup(b, { skip: st.set.map(x => x.dim) }); if (!c) { paint(); return; }
      st.set.push({ dim: c, val: "", src: null }); st.set = dimSort(st.set); paint();
      const cell = body.querySelector(`[data-dval="${st.set.findIndex(x => x.dim === c)}"]`);
      const v = await dimLookup(cell, { dim: c }); const e1 = dimGet(st.set, c); if (v) e1.val = v; paint();
    }
  };
  return p.then(r => { const pop = $("dimPop"); if (pop?._done) pop._done(null); return r === "ok" ? st.set.filter(e => e.val) : null; });
}

// —— 改表头维度、已经有行（BC Purchase / Sales Header UpdateAllLineDim）：问一次。返回 Promise<true = 更新行>
function dimConfirmLines({ dim, from, to, lines }) {
  return fdlg(`<div><h4 title="You may have changed a dimension. Do you want to update the lines?（BC UpdateAllLineDim）">是否更新行上的维度？</h4><div class="desc">表头的维度改了，单据上已经有 ${lines} 行</div></div>
    <p class="dimq">表头的 <b>${dimName(dim)}</b> 从 <b>${from ? dimValName(dim, from) || from : "（空）"}</b> 改成 <b>${to ? dimValName(dim, to) || to : "（空）"}</b>。<br>
    更新行：${lines} 行的${dimName(dim)}都改成${to ? " " + (dimValName(dim, to) || to) : "空"}，行上别的维度不动。<br>只改表头：行不变，以后新加的行才用新值。</p>
    <div class="foot"><button class="btn outline" data-cd="no">只改表头</button><button class="btn" data-cd="yes">更新 ${lines} 行</button></div>`, 460).then(r => r === "yes");   // 关掉 = 否（同 BC 的 Confirm）
}
